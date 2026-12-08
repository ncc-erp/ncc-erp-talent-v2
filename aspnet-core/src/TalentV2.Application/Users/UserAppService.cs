using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Abp.Application.Services;
using Abp.Application.Services.Dto;
using Abp.Authorization;
using Abp.Domain.Entities;
using Abp.Domain.Repositories;
using Abp.Extensions;
using Abp.IdentityFramework;
using Abp.Linq.Extensions;
using Abp.Localization;
using Abp.Runtime.Session;
using Abp.UI;
using TalentV2.Authorization;
using TalentV2.Authorization.Roles;
using TalentV2.Authorization.Users;
using TalentV2.Roles.Dto;
using TalentV2.Users.Dto;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NccCore.Extension;
using Timesheet.Users.Dto;
using TalentV2.Utils;
using TalentV2.UploadFilesService;

namespace TalentV2.Users
{
    [AbpAuthorize]
    public class UserAppService : AsyncCrudAppService<User, UserDto, long, PagedUserResultRequestDto, CreateUserDto, UserDto>, IUserAppService
    {
        private readonly UserManager _userManager;
        private readonly RoleManager _roleManager;
        private readonly IRepository<Role> _roleRepository;
        private readonly IPasswordHasher<User> _passwordHasher;
        private readonly IAbpSession _abpSession;
        private readonly LogInManager _logInManager;
        private readonly UploadAvatarService _filesService;
        public UserAppService(
            IRepository<User, long> repository,
            UserManager userManager,
            RoleManager roleManager,
            IRepository<Role> roleRepository,
            IPasswordHasher<User> passwordHasher,
            IAbpSession abpSession,
            LogInManager logInManager,
            UploadAvatarService fileService)
            : base(repository)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _roleRepository = roleRepository;
            _passwordHasher = passwordHasher;
            _abpSession = abpSession;
            _logInManager = logInManager;
            _filesService = fileService;

            GetPermissionName = PermissionNames.Pages_Users;
            GetAllPermissionName = PermissionNames.Pages_Users_ViewList;
            CreatePermissionName = PermissionNames.Pages_Users_Create;
            UpdatePermissionName = PermissionNames.Pages_Users_Edit;
            DeletePermissionName = PermissionNames.Pages_Users_Delete;
        }

        public override async Task<UserDto> CreateAsync(CreateUserDto input)
        {
            CheckCreatePermission();
            await ValidateRoleAssignmentAsync(input.RoleNames);

            var user = ObjectMapper.Map<User>(input);

            user.TenantId = AbpSession.TenantId;
            user.IsEmailConfirmed = true;

            await _userManager.InitializeOptionsAsync(AbpSession.TenantId);

            CheckErrors(await _userManager.CreateAsync(user, input.Password));

            if (input.RoleNames != null)
            {
                CheckErrors(await _userManager.SetRolesAsync(user, input.RoleNames));
            }

            CurrentUnitOfWork.SaveChanges();

            return MapToEntityDto(user);
        }

        public override async Task<UserDto> UpdateAsync(UserDto input)
        {
            CheckUpdatePermission();
            await ValidateRoleAssignmentAsync(input.RoleNames);

            var user = await _userManager.GetUserByIdAsync(input.Id);
            var existingIsActive = user.IsActive;

            MapToEntity(input, user);

            if (!await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_Users_Activation))
            {
                user.IsActive = existingIsActive;
            }

            CheckErrors(await _userManager.UpdateAsync(user));

            if (input.RoleNames != null)
            {
                CheckErrors(await _userManager.SetRolesAsync(user, input.RoleNames));
            }

            return await GetAsync(input);
        }

        public override async Task DeleteAsync(EntityDto<long> input)
        {
            CheckDeletePermission();

            var user = await _userManager.GetUserByIdAsync(input.Id);
            await _userManager.DeleteAsync(user);
        }

        [AbpAuthorize(PermissionNames.Pages_Users_Activation)]
        public async Task Activate(EntityDto<long> user)
        {
            await Repository.UpdateAsync(user.Id, async (entity) =>
            {
                entity.IsActive = true;
            });
        }

        [AbpAuthorize(PermissionNames.Pages_Users_Activation)]
        public async Task DeActivate(EntityDto<long> user)
        {
            await Repository.UpdateAsync(user.Id, async (entity) =>
            {
                entity.IsActive = false;
            });
        }

        [AbpAuthorize(PermissionNames.Pages_Users, PermissionNames.Pages_Users_Create, PermissionNames.Pages_Users_Edit)]
        public async Task<ListResultDto<RoleDto>> GetRoles()
        {
            var roles = await _roleRepository.GetAllListAsync();
            return new ListResultDto<RoleDto>(ObjectMapper.Map<List<RoleDto>>(roles));
        }

        private async Task ValidateRoleAssignmentAsync(string[] roleNames)
        {
            if (roleNames == null || roleNames.Length == 0)
            {
                return;
            }

            var assignsAdminRole = roleNames.Any(r =>
                !string.IsNullOrWhiteSpace(r) &&
                (string.Equals(r.Trim(), StaticRoleNames.Tenants.Admin, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(r.Trim(), StaticRoleNames.Host.Admin, StringComparison.OrdinalIgnoreCase)));

            if (!assignsAdminRole)
            {
                return;
            }

            if (await PermissionChecker.IsGrantedAsync(PermissionNames.Pages_Roles_Edit))
            {
                return;
            }

            if (AbpSession.UserId.HasValue)
            {
                var currentUser = await _userManager.GetUserByIdAsync(AbpSession.UserId.Value);
                var currentRoles = await _userManager.GetRolesAsync(currentUser);
                if (currentRoles.Any(r =>
                    string.Equals(r, StaticRoleNames.Tenants.Admin, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r, StaticRoleNames.Host.Admin, StringComparison.OrdinalIgnoreCase)))
                {
                    return;
                }
            }

            throw new AbpAuthorizationException("Only administrators may assign the Admin role.");
        }

        public async Task ChangeLanguage(ChangeUserLanguageDto input)
        {
            await SettingManager.ChangeSettingForUserAsync(
                AbpSession.ToUserIdentifier(),
                LocalizationSettingNames.DefaultLanguage,
                input.LanguageName
            );
        }

        protected override User MapToEntity(CreateUserDto createInput)
        {
            var user = ObjectMapper.Map<User>(createInput);
            user.SetNormalizedNames();
            return user;
        }

        protected override void MapToEntity(UserDto input, User user)
        {
            ObjectMapper.Map(input, user);
            user.SetNormalizedNames();
        }

        protected override UserDto MapToEntityDto(User user)
        {
            var roleIds = user.Roles.Select(x => x.RoleId).ToArray();

            var roles = _roleManager.Roles.Where(r => roleIds.Contains(r.Id)).Select(r => r.NormalizedName);

            var userDto = base.MapToEntityDto(user);
            userDto.RoleNames = roles.ToArray();

            return userDto;
        }

        protected override IQueryable<User> CreateFilteredQuery(PagedUserResultRequestDto input)
        {
            var keyword = input.Keyword.EmptyIfNull().Trim().ToLower();
            return Repository.GetAllIncluding(x => x.Roles)
                .WhereIf(!keyword.IsNullOrEmpty(), x => x.UserName.ToLower().Contains(keyword) || x.Name.ToLower().Contains(keyword) || x.EmailAddress.ToLower().Contains(keyword))
                .WhereIf(input.IsActive.HasValue, x => x.IsActive == input.IsActive);
        }

        protected override async Task<User> GetEntityByIdAsync(long id)
        {
            var user = await Repository.GetAllIncluding(x => x.Roles).FirstOrDefaultAsync(x => x.Id == id);

            if (user == null)
            {
                throw new EntityNotFoundException(typeof(User), id);
            }

            return user;
        }

        protected override IQueryable<User> ApplySorting(IQueryable<User> query, PagedUserResultRequestDto input)
        {
            return query.OrderBy(r => r.UserName);
        }

        protected virtual void CheckErrors(IdentityResult identityResult)
        {
            identityResult.CheckErrors(LocalizationManager);
        }

        public async Task<bool> ChangePassword(ChangePasswordDto input)
        {
            await _userManager.InitializeOptionsAsync(AbpSession.TenantId);

            var user = await _userManager.FindByIdAsync(AbpSession.GetUserId().ToString());
            if (user == null)
            {
                throw new Exception("There is no current user!");
            }
            
            if (await _userManager.CheckPasswordAsync(user, input.CurrentPassword))
            {
                CheckErrors(await _userManager.ChangePasswordAsync(user, input.NewPassword));
            }
            else
            {
                CheckErrors(IdentityResult.Failed(new IdentityError
                {
                    Description = "Incorrect password."
                }));
            }

            return true;
        }

        public async Task<bool> ResetPassword(ResetPasswordDto input)
        {
            if (_abpSession.UserId == null)
            {
                throw new UserFriendlyException("Please log in before attempting to reset password.");
            }
            
            var currentUser = await _userManager.GetUserByIdAsync(_abpSession.GetUserId());
            //var loginAsync = await _logInManager.LoginAsync(currentUser.UserName, input.AdminPassword, shouldLockout: false);
            //if (loginAsync.Result != AbpLoginResultType.Success)
            //{
            //    throw new UserFriendlyException("Your 'Admin Password' did not match the one on record.  Please try again.");
            //}
            
            if (currentUser.IsDeleted || !currentUser.IsActive)
            {
                return false;
            }
            
            var roles = await _userManager.GetRolesAsync(currentUser);
            if (!roles.Contains(StaticRoleNames.Tenants.Admin))
            {
                throw new UserFriendlyException("Only administrators may reset passwords.");
            }

            var user = await _userManager.GetUserByIdAsync(input.UserId);
            if (user != null)
            {
                user.Password = _passwordHasher.HashPassword(user, input.NewPassword);
                await CurrentUnitOfWork.SaveChangesAsync();
            }

            return true;
        }

        [HttpPost]
        public async Task<AvatarDto> UpdateYourOwnAvatar([FromForm] FileInputDto input)
        {
            User user = await _userManager.GetUserByIdAsync(AbpSession.UserId.Value);
            var avatarPath = await _filesService.UploadAvatarAsync(input.File);
            user.AvatarPath = avatarPath;
            return new AvatarDto() { 
                AvatarPath = CommonUtils.FullFilePath(avatarPath)
            };
        }

    }
}

