using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using Pulse.Web.Administration;
using Pulse.Web.Data;
using Pulse.Web.Domain;

namespace Pulse.Web.Areas.Identity.Pages.Account;

[AllowAnonymous]
public sealed class RegisterModel(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    ApplicationDbContext context,
    IOptions<PlatformAdminOptions> platformAdmin,
    TimeProvider timeProvider) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string? ReturnUrl { get; set; }

    public void OnGet(string? returnUrl) => ReturnUrl = returnUrl;

    public async Task<IActionResult> OnPostAsync(string? returnUrl, CancellationToken cancellationToken)
    {
        ReturnUrl = returnUrl;

        if (!ModelState.IsValid)
        {
            return Page();
        }

        // The address that will be granted the platform-administrator role is reserved. Registration
        // is anonymous and unverified, so without this an attacker who learned or guessed the
        // configured address could sign up as it and be handed every account on the next restart:
        // the seeder grants the role by matching the email, and an email is a first-come claim.
        if (platformAdmin.Value.IsConfigured
            && string.Equals(Input.Email.Trim(), platformAdmin.Value.Email.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            // Deliberately says nothing about why. Confirming that this address is the administrator's
            // would hand an attacker the one fact they came for.
            ModelState.AddModelError("Input.Email", "That address cannot be registered here.");

            return Page();
        }

        // A user must never exist without a tenant, so the two rows commit together or not at all.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = Input.Organisation.Trim(),
            Plan = PlanTier.Free,
            IsActive = true,
            CreatedAt = timeProvider.GetUtcNow(),
        };

        context.Tenants.Add(tenant);
        await context.SaveChangesAsync(cancellationToken);

        var user = new AppUser { UserName = Input.Email, Email = Input.Email, TenantId = tenant.Id };
        var result = await userManager.CreateAsync(user, Input.Password);

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                // Identity's own wording is "Username 'ops@bigcustomer.com' is already taken", which
                // hands a stranger the one fact Login and ForgotPassword are carefully written not to
                // reveal. Registration cannot conceal it completely - an address that already has an
                // account simply cannot be registered again - so what limits the attack is the `auth`
                // rate limit of five attempts per quarter-hour, not the sentence. But the sentence
                // need not read like a confirmation, and SPEC-04 C-19 already settled what it says.
                ModelState.AddModelError(
                    string.Empty,
                    error.Code is "DuplicateUserName" or "DuplicateEmail"
                        ? "That email address already has an account. Sign in instead, or use another address."
                        : error.Description);
            }

            return Page();
        }

        await transaction.CommitAsync(cancellationToken);
        await signInManager.SignInAsync(user, isPersistent: false);

        return LocalRedirect(returnUrl ?? Url.Content("~/dashboard"));
    }

    public sealed class InputModel
    {
        [Required(ErrorMessage = "Enter the name of your organisation.")]
        [StringLength(255, MinimumLength = 1)]
        [Display(Name = "Organisation name")]
        public string Organisation { get; set; } = string.Empty;

        [Required]
        [EmailAddress]
        [Display(Name = "Email")]
        public string Email { get; set; } = string.Empty;

        [Required]
        [StringLength(PasswordRules.MaximumLength, MinimumLength = PasswordRules.MinimumLength)]
        [DataType(DataType.Password)]
        [Display(Name = "Password")]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [Display(Name = "Confirm password")]
        [Compare(nameof(Password), ErrorMessage = "The two passwords do not match.")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}
