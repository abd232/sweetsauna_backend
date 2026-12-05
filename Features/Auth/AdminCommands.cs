using System.Text;
using backend.Data.Entities;
using Microsoft.AspNetCore.Identity;

namespace backend.Features.Auth;

/// <summary>
/// Server-side command to create an admin account (there's no admin sign-up page):
///
///   dotnet run -- create-admin &lt;username&gt;
///
/// Asks for the password twice (hidden while typing), creates the user with the Admin role and exits.
/// On first login the admin is asked to set up the authenticator app (2FA) — do that right away.
/// </summary>
public static class AdminCommands
{
    public static async Task<int> CreateAdminAsync(IServiceProvider services, string userName)
    {
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<long>>>();

        if (await users.FindByNameAsync(userName) is not null)
        {
            Console.Error.WriteLine($"A user named '{userName}' already exists.");
            return 1;
        }

        var password = ReadPassword("Password (at least 12 characters): ");
        if (password != ReadPassword("Repeat password: "))
        {
            Console.Error.WriteLine("The passwords don't match.");
            return 1;
        }

        if (!await roles.RoleExistsAsync(Roles.Admin))
            await roles.CreateAsync(new IdentityRole<long>(Roles.Admin));

        var user = new AppUser { UserName = userName };
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            foreach (var error in created.Errors) Console.Error.WriteLine(error.Description);
            return 1;
        }

        await users.AddToRoleAsync(user, Roles.Admin);
        Console.WriteLine($"Admin '{userName}' created. Log in at /admin/login and set up the authenticator app.");
        return 0;
    }

    /// <summary>
    /// For a forgotten password or a lost authenticator / recovery codes:
    ///
    ///   dotnet run -- reset-admin &lt;username&gt;
    ///
    /// Sets a new password, turns 2FA off (old authenticator key and recovery codes stop working),
    /// unlocks the account and signs out old sessions. On the next login the admin sets up the
    /// authenticator app again and gets new recovery codes.
    /// </summary>
    public static async Task<int> ResetAdminAsync(IServiceProvider services, string userName)
    {
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var user = await users.FindByNameAsync(userName);
        if (user is null || !await users.IsInRoleAsync(user, Roles.Admin))
        {
            Console.Error.WriteLine($"No admin named '{userName}' was found.");
            return 1;
        }

        var password = ReadPassword("New password (at least 12 characters): ");
        if (password != ReadPassword("Repeat new password: "))
        {
            Console.Error.WriteLine("The passwords don't match. Nothing was changed.");
            return 1;
        }

        // 1. New password. Checked against the password rules first; if it fails, nothing else changes.
        var resetToken = await users.GeneratePasswordResetTokenAsync(user);
        var reset = await users.ResetPasswordAsync(user, resetToken, password);
        if (!reset.Succeeded)
        {
            foreach (var error in reset.Errors) Console.Error.WriteLine(error.Description);
            Console.Error.WriteLine("Nothing was changed.");
            return 1;
        }

        // 2. Turn 2FA off and replace the authenticator key, so the old app entry and old recovery codes are useless.
        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user);
        await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 0); // 0 codes = remove all old ones

        // 3. Unlock the account in case wrong attempts locked it.
        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);

        // 4. Sign out every old session (cookies are checked against the security stamp).
        await users.UpdateSecurityStampAsync(user);

        Console.WriteLine($"Admin '{userName}' was reset. Log in at /admin/login with the new password,");
        Console.WriteLine("then set up the authenticator app again and save the new recovery codes.");
        return 0;
    }

    /// <summary>Reads a line without showing it. Falls back to a plain line when input is piped.</summary>
    private static string ReadPassword(string prompt)
    {
        Console.Write(prompt);
        if (Console.IsInputRedirected)
        {
            Console.WriteLine();
            return Console.ReadLine() ?? "";
        }

        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace)
            {
                if (text.Length > 0) text.Length--;
            }
            else if (!char.IsControl(key.KeyChar))
            {
                text.Append(key.KeyChar);
            }
        }
        Console.WriteLine();
        return text.ToString();
    }
}
