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
