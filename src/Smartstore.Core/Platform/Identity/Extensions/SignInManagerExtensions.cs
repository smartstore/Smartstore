using Microsoft.AspNetCore.Identity;

namespace Smartstore.Core.Identity;

public static class SignInManagerExtensions
{
    /// <summary>
    /// Renews the authentication cookie of the current session if it belongs to <paramref name="customer"/>.
    /// Call this after the customer's credentials were changed successfully, otherwise the session
    /// that made the change is signed out together with all other sessions of the customer.
    /// </summary>
    /// <remarks>
    /// Does nothing if someone else is signed in, e.g. an administrator who edits or impersonates the customer.
    /// </remarks>
    public static async Task RefreshCurrentSignInAsync(this SignInManager<Customer> signInManager, Customer customer)
    {
        Guard.NotNull(signInManager);
        Guard.NotNull(customer);

        var currentUserId = signInManager.UserManager.GetUserId(signInManager.Context.User);
        if (currentUserId == customer.Id.ToStringInvariant())
        {
            await signInManager.RefreshSignInAsync(customer);
        }
    }
}
