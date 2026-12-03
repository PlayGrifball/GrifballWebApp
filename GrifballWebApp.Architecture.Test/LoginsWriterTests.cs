using GrifballWebApp.Application.Identity;
using GrifballWebApp.Historical.Import;
using GrifballWebApp.Infrastructure;
using Mono.Cecil;
using ServerProgram = GrifballWebApp.Server.Program;

namespace GrifballWebApp.Architecture.Test;

/// <summary>
/// Whose sign-in an external account is, is the users' own rule (User.MainAccountLogins, User.TakeLogin). The logins table is
/// written by one class, Application's AccountLogins, which moves them through the user's methods; Identity's UserManager adds
/// and removes a user's own. Nothing else makes, changes, adds or removes a login.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class LoginsWriterTests
{
    private const string Writer = "AccountLogins";

    private static readonly Type[] Hosts = [typeof(AccountLogins), typeof(GrifballContext), typeof(HistoricalImportService), typeof(ServerProgram)];

    private static bool Writes(MethodReference called)
    {
        if (called.DeclaringType is GenericInstanceType set && set.ElementType.Name == "DbSet`1" && set.GenericArguments[0].Name == "UserLogin")
            return called.Name.StartsWith("Add", StringComparison.Ordinal) || called.Name.StartsWith("Remove", StringComparison.Ordinal)
                || called.Name.StartsWith("Update", StringComparison.Ordinal) || called.Name.StartsWith("Attach", StringComparison.Ordinal);
        return called.DeclaringType.Name is "UserLogin" or "IdentityUserLogin`1" && (called.Name == ".ctor" || called.Name.StartsWith("set_", StringComparison.Ordinal));
    }

    [Test]
    public void OnlyAccountLogins_WritesTheLoginsTable()
    {
        var writers = new List<string>();
        foreach (var host in Hosts)
        {
            using var module = ModuleDefinition.ReadModule(host.Assembly.Location);
            foreach (var type in module.GetTypes())
            {
                var outermost = type;
                while (outermost.DeclaringType is not null)
                    outermost = outermost.DeclaringType;
                if (outermost.Name == Writer)
                    continue;
                writers.AddRange(type.Methods.Where(m => m.HasBody)
                    .Where(m => m.Body.Instructions.Any(i => i.Operand is MethodReference called && Writes(called)))
                    .Select(m => $"{type.FullName}.{m.Name}"));
            }
        }

        Assert.That(writers, Is.Empty);
    }
}
