using Abp.Authorization;
using Abp.UI;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Threading.Tasks;
using TalentV2.Authorization;
using TalentV2.Constants.Const;
using TalentV2.DomainServices.CVAutomation.Dto;
using TalentV2.Utils;
using TalentV2.WebServices.ExternalServices.Autobot;

namespace TalentV2.APIs
{
    [AbpAuthorize]
    public class AutobotAppService : TalentV2AppServiceBase
    {
        private readonly AutobotService _autobotService;

        public AutobotAppService(AutobotService autobotService)
        {
            _autobotService = autobotService;
        }

        [HttpPost]
        [AbpAuthorize(PermissionNames.Pages_CandidateStaff_Create, PermissionNames.Pages_CandidateIntern_Create, PermissionNames.Pages_ApplyCV_Create)]
        public async Task<CVExtractionData> GetCVExtractionData(IFormFile file)
        {
            if (file == null || file.Length == 0)
            {
                throw new UserFriendlyException("File is required.");
            }

            CommonUtils.CheckSizeFile(file);
            CommonUtils.CheckFormatFile(file, FileTypes.DOCUMENT);
            return await _autobotService.ExtractCVInformationAsync<CVExtractionData>(file);
        }
    }
}
