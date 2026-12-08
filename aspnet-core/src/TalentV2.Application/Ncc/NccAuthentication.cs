using Abp;
using Abp.Configuration;
using Abp.Dependency;
using Abp.Domain.Uow;
using Abp.Runtime.Session;
using Abp.UI;
using Microsoft.AspNetCore.Mvc.Filters;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using TalentV2.Configuration;
using TalentV2.Constants.Const;
using TalentV2.MultiTenancy;

namespace TalentV2.Ncc
{
    public class NccAuthAttribute : ActionFilterAttribute
    {
        private readonly ISettingManager _settingManager;
        private readonly TenantManager _tenantManager;
        private readonly IAbpSession _abpSession;
        public NccAuthAttribute()
        {
            _settingManager = IocManager.Instance.Resolve<ISettingManager>();
            _tenantManager = IocManager.Instance.Resolve<TenantManager>();
            _abpSession = NullAbpSession.Instance;
        }
        public override void OnActionExecuting(ActionExecutingContext context)
        {
            var secretCode = _settingManager.GetSettingValue(AppSettingNames.TalentSecurityCode);
            var header = context.HttpContext.Request.Headers;
            var securityCodeHeader = header["X-Secret-Key"].ToString();
            if (!IsSecretValid(secretCode, securityCodeHeader))
                throw new UserFriendlyException("Invalid secret code.");

            var abpTenantName = header["Abp-TenantName"].ToString();
            if (string.IsNullOrEmpty(abpTenantName)) return;

            var tenant = _tenantManager.FindByTenancyName(abpTenantName);
            if (tenant == null) 
                throw new Exception($"Not Found Tenant.");

            _abpSession.Use(tenant.Id, null);
        }

        internal static bool IsSecretValid(string configuredSecret, string providedSecret)
        {
            if (string.IsNullOrWhiteSpace(configuredSecret)
                || string.Equals(configuredSecret.Trim(), "yourSecurityCode", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(providedSecret))
            {
                return false;
            }

            var expectedBytes = Encoding.UTF8.GetBytes(configuredSecret);
            var actualBytes = Encoding.UTF8.GetBytes(providedSecret);
            return expectedBytes.Length == actualBytes.Length
                && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
        }
    }
}
