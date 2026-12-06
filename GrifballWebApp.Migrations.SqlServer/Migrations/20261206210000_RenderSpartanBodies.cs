using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <summary>
/// Renders again the equipped Spartans whose body is not the default (a body type other than Medium, or a prosthetic): their
/// pictures were made before the render service drew bodies. Only finished renders of users showing their equipped set; the
/// render job then skips any whose Spartan comes out the same (a core without that option).
/// </summary>
public partial class RenderSpartanBodies : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE [Xbox].[UserSpartanRenders]
            SET [State] = 1
            WHERE [State] = 3
              AND NOT EXISTS (SELECT 1 FROM [Xbox].[UserSpartans] s WHERE s.[UserId] = [Xbox].[UserSpartanRenders].[UserId])
              AND EXISTS (
                SELECT 1 FROM [Auth].[Users] u
                JOIN [Xbox].[XboxUserArmor] a ON a.[XboxUserID] = u.[XboxUserID]
                WHERE u.[Id] = [Xbox].[UserSpartanRenders].[UserId]
                  AND (COALESCE(a.[BodyType], 'Medium') <> 'Medium'
                OR COALESCE(a.[LeftArm], 'None') <> 'None' OR COALESCE(a.[RightArm], 'None') <> 'None'
                OR COALESCE(a.[LeftLeg], 'None') <> 'None' OR COALESCE(a.[RightLeg], 'None') <> 'None'));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Nothing to undo: a render asked for again is only made again
    }
}
