using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Pulse.Web.Domain;
using Pulse.Web.Notifications;

namespace Pulse.Web.Areas.Identity.Pages.Account;

[AllowAnonymous]
public sealed class ForgotPasswordModel(
    UserManager<AppUser> userManager,
    IEmailSender sender,
    IOptions<EmailOptions> options) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        // Sign-in has no tenant yet, so this reads the identity store unscoped in the same way login does.
        var user = await userManager.FindByEmailAsync(Input.Email);

        // Replying differently for a known and an unknown address would make this form a way to test
        // whether somebody is a customer, so both answers look identical and only the work differs.
        if (user is not null)
        {
            await SendLinkAsync(user, cancellationToken);
        }

        return RedirectToPage("./ForgotPasswordConfirmation");
    }

    private async Task SendLinkAsync(AppUser user, CancellationToken cancellationToken)
    {
        var token = await userManager.GeneratePasswordResetTokenAsync(user);

        // The raw token contains characters a mail client would break across a line, so it travels encoded.
        var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        // Built from configuration, never from Request.Host. A link assembled from the request's
        // own Host header lets anyone send a genuine reset mail pointing at a host they control:
        // the victim clicks, and the attacker receives a valid single-use token for their account.
        // The alert mail already builds links this way; this was the one place that did not.
        var path = Url.Page(
            "/Account/ResetPassword",
            pageHandler: null,
            values: new { area = "Identity", code });

        var link = options.Value.BaseUrl.TrimEnd('/') + path;

        await sender.SendAsync(
            new EmailMessage(
                [user.Email!],
                "[Pulse] Reset your password",
                string.Create(CultureInfo.InvariantCulture, $"""
                    Someone asked to reset the password for this Pulse account.

                    Choose a new password:
                    {link}

                    If that was not you, nothing has changed and you can ignore this message.
                    """)),
            cancellationToken);
    }

    public sealed class InputModel
    {
        [Required(ErrorMessage = "Enter the email address you signed up with.")]
        [EmailAddress]
        [Display(Name = "Email")]
        public string Email { get; set; } = string.Empty;
    }
}
