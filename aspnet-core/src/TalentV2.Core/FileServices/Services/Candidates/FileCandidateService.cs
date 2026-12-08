using Abp.Runtime.Session;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using TalentV2.Constants.Const;
using TalentV2.FileServices.Paths;
using TalentV2.FileServices.Providers;
using TalentV2.Utils;

namespace TalentV2.FileServices.Services.Candidates
{
    public class FileCandidateService : IFileCandidateService
    {
        private readonly string FOLDER_SERVICE = "candidates";
        private readonly IAbpSession _session;
        private readonly IFileProvider _fileService;
        private readonly IFilePath _filePath;
        public FileCandidateService(IAbpSession session, IFileProvider fileService, IFilePath filePath)
        {
            _session = session;
            _fileService = fileService;
            _filePath = filePath;
        }
        public async Task<string> UploadCV(IFormFile file)
        {
            CommonUtils.CheckSizeFile(file);
            CommonUtils.CheckFormatFile(file, FileTypes.DOCUMENT);

            var paths = await _filePath.GetPath(FOLDER_SERVICE, PathFolder.FOLDER_CV, _session.TenantId);
            var subUrl = await _fileService.UploadFileAsync(paths, file);

            return subUrl;
        }
        public async Task<string> UploadAvatar(IFormFile file)
        {
            CommonUtils.CheckSizeFile(file);
            CommonUtils.CheckFormatFile(file, FileTypes.IMAGE);

            var paths = await _filePath.GetPath(FOLDER_SERVICE, PathFolder.FOLDER_AVATAR, _session.TenantId);
            var subUrl = await _fileService.UploadFileAsync(paths, file);

            return subUrl;
        }

        private const long MaxDownloadBytes = 104_857_600; // 100 MB

        public static bool IsDisallowedIpAddress(IPAddress address)
        {
            if (address == null)
            {
                return true;
            }

            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.Broadcast) || address.Equals(IPAddress.None))
            {
                return true;
            }

            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = address.GetAddressBytes();
                // 0.0.0.0/8, 10.0.0.0/8, 100.64.0.0/10 (CGNAT), 127.0.0.0/8, 169.254.0.0/16 (link-local/metadata), 172.16.0.0/12, 192.168.0.0/16, >=224.0.0.0 (multicast/reserved)
                if (bytes[0] == 0
                    || bytes[0] == 10
                    || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
                    || bytes[0] == 127
                    || (bytes[0] == 169 && bytes[1] == 254)
                    || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                    || (bytes[0] == 192 && bytes[1] == 168)
                    || bytes[0] >= 224)
                {
                    return true;
                }
                return false;
            }

            if (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var bytes = address.GetAddressBytes();
                if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || address.IsIPv6Teredo)
                {
                    return true;
                }
                // Unique Local Addresses fc00::/7
                if ((bytes[0] & 0xfe) == 0xfc)
                {
                    return true;
                }
                return false;
            }

            return true;
        }

        public static async Task ValidateOutboundUrlAsync(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new ArgumentException("Invalid URL format");
            }

            var host = uri.DnsSafeHost;
            if (string.IsNullOrWhiteSpace(host)
                || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Outbound URL host is not allowed.");
            }

            if (IPAddress.TryParse(host, out var parsedIp))
            {
                if (IsDisallowedIpAddress(parsedIp))
                {
                    throw new InvalidOperationException("Outbound URL IP address is not allowed.");
                }
                return;
            }

            var addresses = await Dns.GetHostAddressesAsync(host);
            if (addresses == null || addresses.Length == 0 || addresses.Any(IsDisallowedIpAddress))
            {
                throw new InvalidOperationException("Outbound URL resolves to a disallowed IP address.");
            }
        }

        public async Task<IFormFile> DownloadFileAsync(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return null;
            }

            string tempFilePath = Path.GetTempFileName();
            FileStream fileStream = null;

            try
            {
                await ValidateOutboundUrlAsync(url);
                var uri = new Uri(url, UriKind.Absolute);

                using (var handler = new HttpClientHandler { AllowAutoRedirect = false })
                using (var httpClient = new HttpClient(handler))
                {
                    httpClient.Timeout = TimeSpan.FromSeconds(60);

                    using (var headResponse = await httpClient.SendAsync(new HttpRequestMessage(HttpMethod.Head, uri)))
                    {
                        if ((int)headResponse.StatusCode >= 300 && (int)headResponse.StatusCode < 400)
                        {
                            throw new InvalidOperationException("Redirects are not allowed.");
                        }

                        if (headResponse.IsSuccessStatusCode && headResponse.Content.Headers.ContentLength.HasValue)
                        {
                            long fileSize = headResponse.Content.Headers.ContentLength.Value;
                            if (fileSize > MaxDownloadBytes)
                            {
                                throw new InvalidOperationException("File too large (max 100MB)");
                            }
                        }
                    }

                    using (var response = await httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead))
                    {
                        if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400)
                        {
                            throw new InvalidOperationException("Redirects are not allowed.");
                        }

                        response.EnsureSuccessStatusCode();

                        if (response.Content.Headers.ContentLength.HasValue && response.Content.Headers.ContentLength.Value > MaxDownloadBytes)
                        {
                            throw new InvalidOperationException("File too large (max 100MB)");
                        }

                        fileStream = new FileStream(tempFilePath, FileMode.Create, FileAccess.Write, FileShare.None);

                        using (var contentStream = await response.Content.ReadAsStreamAsync())
                        {
                            byte[] buffer = new byte[8192];
                            int bytesRead;
                            long totalBytesRead = 0;
                            while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                            {
                                totalBytesRead += bytesRead;
                                if (totalBytesRead > MaxDownloadBytes)
                                {
                                    throw new InvalidOperationException("File too large (max 100MB)");
                                }
                                await fileStream.WriteAsync(buffer, 0, bytesRead);
                            }
                        }

                        fileStream.Close();
                        fileStream.Dispose();
                        fileStream = null;

                        string fileName = null;

                        if (response.Content.Headers.ContentDisposition != null)
                        {
                            fileName = response.Content.Headers.ContentDisposition.FileName?.Trim('"');
                        }

                        if (string.IsNullOrWhiteSpace(fileName))
                        {
                            fileName = Path.GetFileName(uri.LocalPath);
                        }

                        fileName = Path.GetFileName(fileName ?? "download");
                        fileName = string.Join("_", fileName.Split(Path.GetInvalidFileNameChars()));

                        string contentType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";

                        fileStream = new FileStream(tempFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.DeleteOnClose);
                        var fileInfo = new FileInfo(tempFilePath);

                        return new FormFile(
                            fileStream,
                            0,
                            fileInfo.Length,
                            "file",
                            fileName
                        )
                        {
                            Headers = new HeaderDictionary(),
                            ContentType = contentType
                        };
                    }
                }
            }
            catch (Exception)
            {
                if (fileStream != null)
                {
                    fileStream.Close();
                    fileStream.Dispose();
                }

                if (File.Exists(tempFilePath))
                {
                    try
                    {
                        File.Delete(tempFilePath);
                    }
                    catch { }
                }

                return null;
            }
        }
    }
}
