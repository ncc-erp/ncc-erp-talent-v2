using Abp.Authorization;
using Abp.UI;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using TalentV2.Authorization;
using TalentV2.Constants.Dictionary;
using TalentV2.Constants.Enum;
using TalentV2.DomainServices.RequestCVs;
using TalentV2.DomainServices.RequestCVs.Dtos;
using TalentV2.Entities;
using TalentV2.Notifications.Mail;
using TalentV2.Notifications.Mail.Dtos;

namespace TalentV2.APIs
{
    [AbpAuthorize]
    public class MailAppService : TalentV2AppServiceBase
    {
        private readonly IRequestCVManager _requestCVManager;
        private readonly IMailService _mailService;
        public MailAppService(
            IRequestCVManager requestCVManager,
            IMailService mailService
        ) 
        {
            _requestCVManager = requestCVManager;
            _mailService = mailService;
        }
        [HttpGet]
        [AbpAuthorize(PermissionNames.Pages_Mails_ViewList, PermissionNames.Pages_Mails_Preview)]
        public async Task<MailPreviewInfoDto> GetByIdFakeData(long id)
        {
            return await _mailService.GetByIdFakeData(id);
        }
        [HttpGet]
        [AbpAuthorize(PermissionNames.Pages_Mails_Preview, PermissionNames.Pages_Mails_SendMail)]
        public async Task<MailPreviewInfoDto> PreviewBeforeSend(long id, MailFuncEnum emailType)
        {
            await EnsureCanPreviewMailTypeAsync(emailType);
            return await _mailService.PreviewContentMail(id, emailType);
        }
        [HttpPost]
        [AbpAuthorize(PermissionNames.Pages_Mails_SendMail)]
        public async Task<string> SendMail(MailPreviewInfoDto message)
        {
            _mailService.Send(message);
            return "Sent Successfully";
        }
        [HttpGet]
        [AbpAuthorize(PermissionNames.Pages_Mails_ViewList, PermissionNames.Pages_Mails_Edit)]
        public async Task<MailPreviewInfoDto> Get(long id)
        {
            return await _mailService.GetById(id);
        }

        private async Task EnsureCanPreviewMailTypeAsync(MailFuncEnum emailType)
        {
            if (emailType == MailFuncEnum.AcceptedOfferJob)
            {
                var canViewSalary = await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_Offers_ViewSalary)
                    || await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_CandidateStaff_ViewDetail_RequestCV_ViewSalary);
                if (!canViewSalary)
                {
                    throw new AbpAuthorizationException("You do not have permission to preview staff offer salary details.");
                }
            }
            else if (emailType == MailFuncEnum.AcceptedOfferInternship)
            {
                var canViewSalary = await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_Offers_ViewSalary)
                    || await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_CandidateIntern_ViewDetail_RequestCV_ViewSalary);
                if (!canViewSalary)
                {
                    throw new AbpAuthorizationException("You do not have permission to preview internship offer salary details.");
                }
            }
            else if (emailType == MailFuncEnum.ScheduledTest)
            {
                var canAccessLmsMail = await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_Mails_SendMail)
                    || await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_CandidateStaff_ViewDetail_RequestCV_SendMail)
                    || await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_CandidateIntern_ViewDetail_RequestCV_SendMail)
                    || await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_CandidateStaff_ViewDetail_RequestCV_CreateAccountLMS)
                    || await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_CandidateIntern_ViewDetail_RequestCV_CreateAccountLMS);
                if (!canAccessLmsMail)
                {
                    throw new AbpAuthorizationException("You do not have permission to preview scheduled test credentials.");
                }
            }
        }
        [HttpGet]
        [AbpAuthorize(PermissionNames.Pages_Mails_ViewList)]
        public async Task<List<MailDto>> GetAll()
        {
            return await _mailService.GetAllMailTemplate();
        }
        [HttpPut]
        [AbpAuthorize(PermissionNames.Pages_Mails_Edit)]
        public async Task<MailDto> Update(MailPreviewInfoDto input)
        {
            var mail = await WorkScope.GetAsync<EmailTemplate>(input.TemplateId);
            mail.BodyMessage = input.BodyMessage;
            mail.Subject = input.Subject;

            var ccs = string.Join(",", input.CCs);
            mail.CCs = ccs;

            await CurrentUnitOfWork.SaveChangesAsync();
            return await _mailService.IQGetEmailTemplate()
                .FirstOrDefaultAsync(s => s.Id == input.TemplateId);
        }
    }
}
