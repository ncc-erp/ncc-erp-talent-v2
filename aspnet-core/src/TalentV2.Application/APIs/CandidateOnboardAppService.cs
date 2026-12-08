using Abp.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NccCore.Extension;
using NccCore.Paging;
using System;
using System.Linq;
using System.Threading.Tasks;
using TalentV2.Authorization;
using TalentV2.Constants.Enum;
using TalentV2.DomainServices.Candidates;
using TalentV2.DomainServices.Candidates.Dtos;
using TalentV2.DomainServices.RequestCVs;
using TalentV2.DomainServices.RequestCVs.Dtos;
using TalentV2.Entities;
using TalentV2.Utils;
using TalentV2.WebServices.InternalServices.HRM;

namespace TalentV2.APIs
{
    [AbpAuthorize]
    public class CandidateOnboardAppService : TalentV2AppServiceBase
    {
        private readonly IRequestCVManager _candidateOnboardManager;
        private readonly ICandidateManager _candidateManager;
        private readonly HRMService _hrmService;
        public CandidateOnboardAppService(
            IRequestCVManager candidateOnboardManager,
            ICandidateManager candidateManager,
            HRMService hrmService
        )
        {
            _candidateOnboardManager = candidateOnboardManager;
            _candidateManager = candidateManager;
            _hrmService = hrmService;
        }
        [HttpPost]
        [AbpAuthorize(PermissionNames.Pages_Onboards_ViewList)]
        public async Task<GridResult<CandidateOfferDto>> GetAllPaging(CandidateOnboardFilterPaging param)
        {
            var query = _candidateOnboardManager
                .IQGetRequestCV()
                .Where(q => CommonUtils.ListStatusCandidateOnboard.Select(x => (RequestCVStatus)x.Id).Contains(q.RequestCVStatus))
                .Where(q => !param.FromDate.HasValue || q.OnboardDate.Value.Date >= param.FromDate.Value.Date)
                .Where(q => !param.ToDate.HasValue || q.OnboardDate.Value.Date <= param.ToDate.Value.Date) ;

            var result = await query.GetGridResult(query, param);
            if (result?.Items != null && !await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_Offers_ViewSalary))
            {
                foreach (var item in result.Items)
                {
                    item.Salary = 0;
                }
            }
            return result;
        }
        [HttpPut]
        [AbpAuthorize(PermissionNames.Pages_Onboards_Edit)]
        public async Task<CandidateOfferDto> Update(UpdateCandidateOnboardDto input)
        {
            var requestCV = await WorkScope.GetAsync<RequestCV>(input.Id);
            var requestCvId = await _candidateOnboardManager.UpdateCandidateOnboard(input);
            await _candidateManager.CreateRequestCVHistory(new HistoryRequestCVDto
            {
                Id = requestCvId,
                Status = input.Status,
                OnboardDate = input.OnboardDate,
            });
            await _candidateManager.CreateRequestCVStatusChangeHistory(new StatusChangeRequestCVDto
            {
                Id = requestCvId,
                FromStatus = requestCV.Status,
                ToStatus = input.Status,
            });

            if (input.Status == RequestCVStatus.AcceptedOffer || input.Status == RequestCVStatus.RejectedOffer)
            {
                _candidateManager.UpdateHrmTempEmployee(requestCvId);
            }

            var updated = await _candidateOnboardManager
                .IQGetRequestCV()
                .FirstOrDefaultAsync(s => s.Id == requestCvId);

            if (updated != null && !await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_Offers_ViewSalary))
            {
                updated.Salary = 0;
            }

            return updated;
        }

        [HttpGet]
        [AbpAuthorize(PermissionNames.Pages_Onboards_Edit)]
        public async Task<long> UpdateHrmTempEmployee(long requestCvId)
        {
            _candidateManager.UpdateHrmTempEmployee(requestCvId);

            return requestCvId;
        }
    }
}
