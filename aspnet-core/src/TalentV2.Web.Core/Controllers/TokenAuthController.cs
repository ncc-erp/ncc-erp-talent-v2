using Abp.Authorization;
using Abp.Authorization.Users;
using Abp.Configuration;
using Abp.MultiTenancy;
using Abp.Runtime.Security;
using Abp.UI;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using TalentV2.Authentication.External;
using TalentV2.Authentication.JwtBearer;
using TalentV2.Authorization;
using TalentV2.Authorization.Dto;
using TalentV2.Authorization.Users;
using TalentV2.Configuration;
using TalentV2.Controllers.Dtos;
using TalentV2.Models.TokenAuth;
using TalentV2.MultiTenancy;
using TalentV2.WebServices.ExternalServices.Mezon;

namespace TalentV2.Controllers
{
    [Route("api/[controller]/[action]")]
    public class TokenAuthController : TalentV2ControllerBase
    {
        private readonly LogInManager _logInManager;
        private readonly ITenantCache _tenantCache;
        private readonly AbpLoginResultTypeHelper _abpLoginResultTypeHelper;
        private readonly TokenAuthConfiguration _configuration;
        private readonly IExternalAuthConfiguration _externalAuthConfiguration;
        private readonly IExternalAuthManager _externalAuthManager;
        private readonly UserRegistrationManager _userRegistrationManager;
        private readonly MezonService _mezonService;

        public TokenAuthController(
            LogInManager logInManager,
            ITenantCache tenantCache,
            AbpLoginResultTypeHelper abpLoginResultTypeHelper,
            TokenAuthConfiguration configuration,
            IExternalAuthConfiguration externalAuthConfiguration,
            IExternalAuthManager externalAuthManager,
            UserRegistrationManager userRegistrationManager,
            MezonService mezonService)
        {
            _logInManager = logInManager;
            _tenantCache = tenantCache;
            _abpLoginResultTypeHelper = abpLoginResultTypeHelper;
            _configuration = configuration;
            _externalAuthConfiguration = externalAuthConfiguration;
            _externalAuthManager = externalAuthManager;
            _userRegistrationManager = userRegistrationManager;
            _mezonService = mezonService;
        }

        [HttpPost]
        public async Task<AuthenticateResultModel> Authenticate([FromBody] AuthenticateModel model)
        {
            var enableNormalLoginValue = await SettingManager.GetSettingValueForApplicationAsync(AppSettingNames.EnableNormalLogin);
            if (!bool.TryParse(enableNormalLoginValue, out var isNormalLoginEnabled) || !isNormalLoginEnabled)
            {
                throw new UserFriendlyException("Normal login is disabled.");
            }

            var loginResult = await GetLoginResultAsync(
                model.UserNameOrEmailAddress,
                model.Password,
                GetTenancyNameOrNull()
            );

            var accessToken = CreateAccessToken(CreateJwtClaims(loginResult.Identity));

            return new AuthenticateResultModel
            {
                AccessToken = accessToken,
                EncryptedAccessToken = GetEncryptedAccessToken(accessToken),
                ExpireInSeconds = (int)_configuration.Expiration.TotalSeconds,
                UserId = loginResult.User.Id
            };
        }

        private const string MezonOAuthStateCookieName = "Talent.MezonOAuthState";

        [HttpGet]
        public IActionResult MezonRedirect()
        {
            var state = MezonService.GenerateSecureOAuthState();
            SetMezonOAuthStateCookie(state);
            var authUrl = _mezonService.GenerateOAuthUrl(state);
            return Redirect(authUrl);
        }

        [HttpGet]
        public IActionResult MezonSilentOAuthUrl()
        {
            var state = MezonService.GenerateSecureOAuthState();
            SetMezonOAuthStateCookie(state);
            var authUrl = _mezonService.GenerateOAuthUrlSilent(state);
            return Ok(authUrl);
        }

        //[HttpPost]
        //public async Task<AuthenticateResultModel> GoogleAuthenticate([FromBody] TokenDto model)
        //{
        //    Logger.Info("GoogleAuthenticate");
        //    var loginResult = await GetLoginResultGoogleAsync(
        //        model.googleToken,
        //        GetTenancyNameOrNull(),
        //        model.secretCode
        //    );

        //    Logger.Info("GoogleAuthenticate");

        //    var accessToken = CreateAccessToken(CreateJwtClaims(loginResult.Identity));

        //    return new AuthenticateResultModel
        //    {
        //        AccessToken = accessToken,
        //        EncryptedAccessToken = GetEncryptedAccessToken(accessToken),
        //        ExpireInSeconds = (int)_configuration.Expiration.TotalSeconds,
        //        UserId = loginResult.User.Id
        //    };
        //}

        [HttpPost]
        public async Task<AuthenticateResultModel> MezonHashAuthenticate([FromBody] MezonHashAuthDto model)
        {
            var loginResult = await GetLoginResultMezonHashAsync(
               model
            );

            var accessToken = CreateAccessToken(CreateJwtClaims(loginResult.Identity));
            return new AuthenticateResultModel
            {
                AccessToken = accessToken,
                EncryptedAccessToken = GetEncryptedAccessToken(accessToken),
                ExpireInSeconds = (int)_configuration.Expiration.TotalSeconds,
                UserId = loginResult.User.Id
            };
        }

        [HttpPost]
        public async Task<AuthenticateResultModel> MezonAuthenticate([FromBody] OAuth2TokenDto model)
        {
            ValidateAndConsumeMezonOAuthState(model?.State);

            Logger.Info("MezonAuthenticate");
            var loginResult = await GetLoginResultMezonAsync(
                model.Token,
                GetTenancyNameOrNull()
            );

            Logger.Info("MezonAuthenticate");

            var accessToken = CreateAccessToken(CreateJwtClaims(loginResult.Identity));

            return new AuthenticateResultModel
            {
                AccessToken = accessToken,
                EncryptedAccessToken = GetEncryptedAccessToken(accessToken),
                ExpireInSeconds = (int)_configuration.Expiration.TotalSeconds,
                UserId = loginResult.User.Id
            };
        }

        private CookieOptions BuildMezonOAuthStateCookieOptions(DateTimeOffset? expires = null)
        {
            return new CookieOptions
            {
                HttpOnly = true,
                Secure = Request?.IsHttps ?? true,
                SameSite = SameSiteMode.Lax,
                Path = "/",
                Expires = expires,
                IsEssential = true
            };
        }

        private void SetMezonOAuthStateCookie(string state)
        {
            Response?.Cookies.Append(
                MezonOAuthStateCookieName,
                state,
                BuildMezonOAuthStateCookieOptions(DateTimeOffset.UtcNow.AddMinutes(10)));
        }

        private void ValidateAndConsumeMezonOAuthState(string providedState)
        {
            var expectedState = Request?.Cookies[MezonOAuthStateCookieName];
            Response?.Cookies.Delete(MezonOAuthStateCookieName, BuildMezonOAuthStateCookieOptions());

            if (string.IsNullOrWhiteSpace(expectedState) || string.IsNullOrWhiteSpace(providedState))
            {
                throw new UserFriendlyException("Invalid or expired OAuth state. Please sign in again.");
            }

            var expectedBytes = Encoding.UTF8.GetBytes(expectedState);
            var providedBytes = Encoding.UTF8.GetBytes(providedState);
            if (expectedBytes.Length != providedBytes.Length
                || !CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
            {
                throw new UserFriendlyException("Invalid or expired OAuth state. Please sign in again.");
            }
        }

        private async Task<AbpLoginResult<Tenant, User>> GetLoginResultMezonAsync(string token, string tenancyName)
        {
            Logger.Info("GetLoginResultMezonAsync");
            var loginResult = await _logInManager.LoginOAuth2Async(token, tenancyName, false);

            switch (loginResult.Result)
            {
                case AbpLoginResultType.Success:
                    return loginResult;
                default:
                    throw _abpLoginResultTypeHelper.CreateExceptionForFailedLoginAttempt(loginResult.Result, null, tenancyName);
            }
        }

        private async Task<AbpLoginResult<Tenant, User>> GetLoginResultMezonHashAsync(MezonHashAuthDto authDto)
        {
            Logger.Info("GetLoginResultMezonHashAsync");
            var loginResult = await _logInManager.LoginHashMezonAsnyc(authDto);

            switch (loginResult.Result)
            {
                case AbpLoginResultType.Success:
                    return loginResult;
                default:
                    throw _abpLoginResultTypeHelper.CreateExceptionForFailedLoginAttempt(loginResult.Result, null, authDto.TenancyName);
            }
        }

        private async Task<AbpLoginResult<Tenant, User>> GetLoginResultGoogleAsync(string token, string tenancyName, string secretCode)
        {
            Logger.Info("GetLoginResultGoogleAsync");
            var loginResult = await _logInManager.LoginAsyncNoPass(token, secretCode, tenancyName, false);

            switch (loginResult.Result)
            {
                case AbpLoginResultType.Success:
                    return loginResult;
                default:
                    throw _abpLoginResultTypeHelper.CreateExceptionForFailedLoginAttempt(loginResult.Result, null, tenancyName);
            }
        }

        [HttpGet]
        public List<ExternalLoginProviderInfoModel> GetExternalAuthenticationProviders()
        {
            return ObjectMapper.Map<List<ExternalLoginProviderInfoModel>>(_externalAuthConfiguration.Providers);
        }

        [HttpPost]
        public async Task<ExternalAuthenticateResultModel> ExternalAuthenticate([FromBody] ExternalAuthenticateModel model)
        {
            var externalUser = await GetExternalUserInfo(model);

            var loginResult = await _logInManager.LoginAsync(new UserLoginInfo(model.AuthProvider, model.ProviderKey, model.AuthProvider), GetTenancyNameOrNull());

            switch (loginResult.Result)
            {
                case AbpLoginResultType.Success:
                    {
                        var accessToken = CreateAccessToken(CreateJwtClaims(loginResult.Identity));
                        return new ExternalAuthenticateResultModel
                        {
                            AccessToken = accessToken,
                            EncryptedAccessToken = GetEncryptedAccessToken(accessToken),
                            ExpireInSeconds = (int)_configuration.Expiration.TotalSeconds
                        };
                    }
                case AbpLoginResultType.UnknownExternalLogin:
                    {
                        var newUser = await RegisterExternalUserAsync(externalUser);
                        if (!newUser.IsActive)
                        {
                            return new ExternalAuthenticateResultModel
                            {
                                WaitingForActivation = true
                            };
                        }

                        // Try to login again with newly registered user!
                        loginResult = await _logInManager.LoginAsync(new UserLoginInfo(model.AuthProvider, model.ProviderKey, model.AuthProvider), GetTenancyNameOrNull());
                        if (loginResult.Result != AbpLoginResultType.Success)
                        {
                            throw _abpLoginResultTypeHelper.CreateExceptionForFailedLoginAttempt(
                                loginResult.Result,
                                model.ProviderKey,
                                GetTenancyNameOrNull()
                            );
                        }

                        var accessToken = CreateAccessToken(CreateJwtClaims(loginResult.Identity));

                        return new ExternalAuthenticateResultModel
                        {
                            AccessToken = accessToken,
                            EncryptedAccessToken = GetEncryptedAccessToken(accessToken),
                            ExpireInSeconds = (int)_configuration.Expiration.TotalSeconds
                        };
                    }
                default:
                    {
                        throw _abpLoginResultTypeHelper.CreateExceptionForFailedLoginAttempt(
                            loginResult.Result,
                            model.ProviderKey,
                            GetTenancyNameOrNull()
                        );
                    }
            }
        }

        private async Task<User> RegisterExternalUserAsync(ExternalAuthUserInfo externalUser)
        {

            var user = await _userRegistrationManager.RegisterAsync(
                externalUser.Name,
                externalUser.Surname,
                externalUser.EmailAddress,
                externalUser.EmailAddress,
                Authorization.Users.User.CreateRandomPassword(),
                true
            );

            user.Logins = new List<UserLogin>
                {
                    new UserLogin
                    {
                        LoginProvider = externalUser.Provider,
                        ProviderKey = externalUser.ProviderKey,
                        TenantId = user.TenantId
                    }
                };

            await CurrentUnitOfWork.SaveChangesAsync();

            return user;
        }

        private async Task<ExternalAuthUserInfo> GetExternalUserInfo(ExternalAuthenticateModel model)
        {
            var userInfo = await _externalAuthManager.GetUserInfo(model.AuthProvider, model.ProviderAccessCode);
            if (userInfo.ProviderKey != model.ProviderKey)
            {
                throw new UserFriendlyException(L("CouldNotValidateExternalUser"));
            }

            return userInfo;
        }

        private string GetTenancyNameOrNull()
        {
            if (!AbpSession.TenantId.HasValue)
            {
                return null;
            }

            return _tenantCache.GetOrNull(AbpSession.TenantId.Value)?.TenancyName;
        }

        private async Task<AbpLoginResult<Tenant, User>> GetLoginResultAsync(string usernameOrEmailAddress, string password, string tenancyName)
        {
            var loginResult = await _logInManager.LoginAsync(usernameOrEmailAddress, password, tenancyName);

            switch (loginResult.Result)
            {
                case AbpLoginResultType.Success:
                    return loginResult;
                default:
                    throw _abpLoginResultTypeHelper.CreateExceptionForFailedLoginAttempt(loginResult.Result, usernameOrEmailAddress, tenancyName);
            }
        }

        private string CreateAccessToken(IEnumerable<Claim> claims, TimeSpan? expiration = null)
        {
            var now = DateTime.UtcNow;

            var jwtSecurityToken = new JwtSecurityToken(
                issuer: _configuration.Issuer,
                audience: _configuration.Audience,
                claims: claims,
                notBefore: now,
                expires: now.Add(expiration ?? _configuration.Expiration),
                signingCredentials: _configuration.SigningCredentials
            );

            return new JwtSecurityTokenHandler().WriteToken(jwtSecurityToken);
        }

        private static List<Claim> CreateJwtClaims(ClaimsIdentity identity)
        {
            var claims = identity.Claims.ToList();
            var nameIdClaim = claims.First(c => c.Type == ClaimTypes.NameIdentifier);

            // Specifically add the jti (random nonce), iat (issued timestamp), and sub (subject/user) claims.
            claims.AddRange(new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, nameIdClaim.Value),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim(JwtRegisteredClaimNames.Iat, DateTimeOffset.Now.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)
            });

            return claims;
        }

        private string GetEncryptedAccessToken(string accessToken)
        {
            return SimpleStringCipher.Instance.Encrypt(accessToken);
        }
    }
}
