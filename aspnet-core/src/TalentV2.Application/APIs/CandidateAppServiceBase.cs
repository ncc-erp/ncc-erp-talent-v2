using Abp.Authorization;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TalentV2.Authorization;
using TalentV2.Constants.Enum;
using TalentV2.DomainServices.Candidates.Dtos;
using TalentV2.Entities;

namespace TalentV2.APIs
{
    public abstract class CandidateAppServiceBase : TalentV2AppServiceBase
    {
        protected abstract UserType ExpectedUserType { get; }
        protected abstract string ViewCapabilityPermission { get; }
        protected abstract string ViewApplicationResultPermission { get; }
        protected abstract string ViewSalaryPermission { get; }
        protected abstract string EditSalaryPermission { get; }
        protected abstract string EditApplicationStatusPermission { get; }
        protected abstract string CreateAccountLmsPermission { get; }
        protected abstract string SendMailRequestCvPermission { get; }

        protected async Task<bool> IsInterviewerOnlyScopeAsync()
        {
            var isViewOnlyMe = await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_Interviews_ViewOnlyMe);
            var isViewAll = await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_Interviews_ViewList);
            return isViewOnlyMe && !isViewAll;
        }

        protected async Task EnsureCanAccessCVAsync(long cvId)
        {
            var cv = await WorkScope.GetAll<CV>()
                .Where(x => x.Id == cvId)
                .Select(x => new { x.Id, x.UserType })
                .FirstOrDefaultAsync();

            if (cv == null)
            {
                return;
            }

            if (cv.UserType != ExpectedUserType)
            {
                throw new AbpAuthorizationException($"You do not have permission to access this {cv.UserType} candidate from this endpoint.");
            }

            if (await IsInterviewerOnlyScopeAsync())
            {
                var currentUserId = AbpSession.UserId;
                var isAssigned = currentUserId.HasValue && await WorkScope.GetAll<RequestCVInterview>()
                    .AnyAsync(i => i.RequestCV.CVId == cvId && i.InterviewId == currentUserId.Value);

                if (!isAssigned)
                {
                    throw new AbpAuthorizationException("You can only access candidates assigned to your interviews.");
                }
            }
        }

        protected async Task EnsureCanAccessRequestCVAsync(long requestCvId)
        {
            var requestCv = await WorkScope.GetAll<RequestCV>()
                .Where(x => x.Id == requestCvId)
                .Select(x => new { x.Id, x.CVId, x.CV.UserType })
                .FirstOrDefaultAsync();

            if (requestCv == null)
            {
                return;
            }

            if (requestCv.UserType != ExpectedUserType)
            {
                throw new AbpAuthorizationException($"You do not have permission to access this {requestCv.UserType} candidate from this endpoint.");
            }

            if (await IsInterviewerOnlyScopeAsync())
            {
                var currentUserId = AbpSession.UserId;
                var isAssigned = currentUserId.HasValue && await WorkScope.GetAll<RequestCVInterview>()
                    .AnyAsync(i => i.RequestCVId == requestCvId && i.InterviewId == currentUserId.Value);

                if (!isAssigned)
                {
                    throw new AbpAuthorizationException("You can only access candidates assigned to your interviews.");
                }
            }
        }

        protected async Task EnsureCanAccessCapabilityResultAsync(long capabilityResultId)
        {
            var requestCvId = await WorkScope.GetAll<RequestCVCapabilityResult>()
                .Where(x => x.Id == capabilityResultId)
                .Select(x => (long?)x.RequestCVId)
                .FirstOrDefaultAsync();

            if (requestCvId.HasValue)
            {
                await EnsureCanAccessRequestCVAsync(requestCvId.Value);
            }
        }

        protected async Task EnsureCanAccessCVSkillAsync(long cvSkillId)
        {
            var cvId = await WorkScope.GetAll<CVSkill>()
                .Where(x => x.Id == cvSkillId)
                .Select(x => (long?)x.CVId)
                .FirstOrDefaultAsync();

            if (cvId.HasValue)
            {
                await EnsureCanAccessCVAsync(cvId.Value);
            }
        }

        protected async Task EnsureCanAccessCVEducationAsync(long cvEducationId)
        {
            var cvId = await WorkScope.GetAll<CVEducation>()
                .Where(x => x.Id == cvEducationId)
                .Select(x => (long?)x.CVId)
                .FirstOrDefaultAsync();

            if (cvId.HasValue)
            {
                await EnsureCanAccessCVAsync(cvId.Value);
            }
        }

        protected async Task ApplyCurrentRequisitionFieldPermissionsAsync(CurrentRequisitionCandidateDto result)
        {
            if (result == null)
            {
                return;
            }

            if (!await PermissionChecker.IsGrantedAsync(ViewCapabilityPermission))
            {
                result.CapabilityCandidate = new List<CapabilityCandidateDto>();
            }

            if (!await PermissionChecker.IsGrantedAsync(ViewApplicationResultPermission))
            {
                result.ApplicationResult = null;
                return;
            }

            await ApplyApplicationResultFieldPermissionsAsync(result.ApplicationResult);
        }

        protected async Task ApplyApplicationResultFieldPermissionsAsync(ApplicationResultCandidateDto applicationResult)
        {
            if (applicationResult == null)
            {
                return;
            }

            if (!await PermissionChecker.IsGrantedAsync(ViewSalaryPermission))
            {
                applicationResult.Salary = 0;
            }

            var canViewLms = await PermissionChecker.IsGrantedAsync(CreateAccountLmsPermission)
                || await PermissionChecker.IsGrantedAsync(SendMailRequestCvPermission);

            if (!canViewLms)
            {
                applicationResult.LMSInfo = null;
            }
        }

        protected async Task EnforceUpdateApplicationResultPermissionsAsync(UpdateApplicationResultDto input)
        {
            if (input == null)
            {
                return;
            }

            await EnsureCanAccessRequestCVAsync(input.RequestCvId);

            var existing = await WorkScope.GetAll<RequestCV>()
                .Where(x => x.Id == input.RequestCvId)
                .Select(x => new { x.Status, x.Salary, x.LMSInfo })
                .FirstOrDefaultAsync();

            if (existing == null)
            {
                return;
            }

            var canEditStatus = await PermissionChecker.IsGrantedAsync(EditApplicationStatusPermission);
            if (!canEditStatus && input.Status != existing.Status)
            {
                throw new AbpAuthorizationException("You do not have permission to edit application status.");
            }

            var canEditSalary = await PermissionChecker.IsGrantedAsync(EditSalaryPermission);
            if (!canEditSalary)
            {
                var canViewSalary = await PermissionChecker.IsGrantedAsync(ViewSalaryPermission);
                var attemptedSalaryChange = canViewSalary
                    ? input.Salary != existing.Salary
                    : (input.Salary != 0 && input.Salary != existing.Salary);

                if (attemptedSalaryChange)
                {
                    throw new AbpAuthorizationException("You do not have permission to edit salary.");
                }

                input.Salary = existing.Salary;
            }

            var canEditLms = await PermissionChecker.IsGrantedAsync(CreateAccountLmsPermission)
                || await PermissionChecker.IsGrantedAsync(SendMailRequestCvPermission);

            if (!canEditLms)
            {
                input.LMSInfo = existing.LMSInfo;
            }
        }
    }
}
