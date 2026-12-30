using GlurSolutions.Web.Security;
using Microsoft.AspNetCore.Mvc;

namespace GlurSolutions.Web.Pages.Admin;

/// <summary>The "Update website now" button in the banner that the layout shows while the website is out of date.</summary>
public class UpdateWebsiteModel : AdminPageModel
{
    public IActionResult OnGet() => RedirectToPage("/Admin/Index");

    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        if (await RefreshSnapshotAsync("The website could not be updated. Try again in a few minutes.")) Flash("The website is up to date.");
        return LocalRedirect(AdminSecurity.SafeReturn(Url, returnUrl));
    }
}
