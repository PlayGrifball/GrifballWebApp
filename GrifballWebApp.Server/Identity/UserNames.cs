using GrifballWebApp.Domain.Players;
using Microsoft.AspNetCore.Identity;

namespace GrifballWebApp.Server.Identity;

public static class UserNames
{
    /// <summary>The name as a user name (the characters Identity allows), numbered when it is taken.</summary>
    public static async Task<string> FreeUserName(this UserManager<User> users, string? wanted)
    {
        var allowed = users.Options.User.AllowedUserNameCharacters;
        var stem = new string((wanted ?? "").Where(c => string.IsNullOrEmpty(allowed) || allowed.Contains(c)).ToArray());
        if (stem.Length == 0)
            stem = "player";
        var name = stem;
        var number = 1;
        while (await users.FindByNameAsync(name) is not null)
            name = stem + ++number;
        return name;
    }
}
