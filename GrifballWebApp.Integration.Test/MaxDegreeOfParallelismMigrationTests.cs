using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// SQL Server sees every core of its node whatever its CPU limit, so a parallel plan on a one-CPU container spends its
/// time throttled and reserves a grant per thread: the database runs each query on one.
/// </summary>
[TestFixture]
public class MaxDegreeOfParallelismMigrationTests
{
    [Test]
    public async Task Migrated_ASqlServerDatabaseRunsQueriesSingleThreaded()
    {
        var context = await TestDatabase.NewGrifballContext();
        try
        {
            if (!context.Database.IsSqlServer())
                Assert.Ignore("SQL Server's setting.");

            var maxdop = await context.Database
                .SqlQueryRaw<int>("SELECT CAST(value AS int) AS Value FROM sys.database_scoped_configurations WHERE name = 'MAXDOP'")
                .SingleAsync();

            Assert.That(maxdop, Is.EqualTo(1));
        }
        finally
        {
            await context.DropDatabaseAndDispose();
        }
    }
}
