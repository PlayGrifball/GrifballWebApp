using GrifballWebApp.Server.Excel;
using Google.Apis.Sheets.v4;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Quartz;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Jobs;
using GrifballWebApp.Infrastructure.Excel;
using GrifballWebApp.Infrastructure.Jobs;

namespace GrifballWebApp.Server.Test;

/// <summary>ExcelServiceTests's unit tests: no database, host, file or network. Its other tests stay in
/// GrifballWebApp.Integration.Test.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class ExcelServiceUnitTests
{
    [TestCase(nameof(ExcelController.DefaultSheetInfo))]
    [TestCase(nameof(ExcelController.AppendMatch))]
    public void Controller_Actions_RequireCommissionerOrSysadmin(string action)
    {
        // On the controller, so every action has it
        var attr = ControllerTestHelpers.ActionAuthorize(typeof(ExcelController), action) ?? ControllerTestHelpers.ClassAuthorize(typeof(ExcelController));
        Assert.That(attr, Is.Not.Null);
        Assert.That(attr!.Roles, Is.EqualTo("Commissioner,Sysadmin"));
    }

    [Test]
    public void SheetDto_RoundTripsASheet()
    {
        var sheet = new SheetInfo { Name = "Season 9", SpreadsheetID = "sheet-1", SheetName = "Matches" };

        var info = SheetDto.From(sheet).ToInfo();

        Assert.That((info.Name, info.SpreadsheetID, info.SheetName), Is.EqualTo(("Season 9", "sheet-1", "Matches")));
    }
}
