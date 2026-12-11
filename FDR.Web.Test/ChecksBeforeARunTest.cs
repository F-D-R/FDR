using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Razor.Hosting;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // A command page refuses a run it can't start: it's shown again with the reason, and no run starts
    public class ChecksBeforeARunTest : WebTestBase
    {
        public static IEnumerable<Operation> CommandsWithPages() => PagesTest.CommandsWithPages();

        public static IEnumerable<Operation> CommandsWithConfigurations() => CommandsWithPages().Where(command => typeof(ConfigPageModel).IsAssignableFrom(PageModelOf(command)));

        // As the web has it compiled
        private static Type PageModelOf(Operation command) => typeof(WebApp).Assembly.GetCustomAttributes<RazorCompiledItemAttribute>()
            .Single(item => item.Identifier == $"/Pages/{command}.cshtml").Type.GetProperty("Model")!.PropertyType;

        // The made-up configuration of the page, as a default one may not pass its own checks (Import's has no destination)
        private static string AddressOf(Operation command) => CommandsWithConfigurations().Contains(command) ? $"/{command}?config={ConfigurationOf(command)}" : $"/{command}";

        private static string ConfigurationOf(Operation command) => "test-" + command.ToString().ToLowerInvariant();

        private string NewFolder(params string[] names)
        {
            var path = Path.Combine([tempFolderPath, .. names]);
            Directory.CreateDirectory(path);
            return path;
        }

        private string NotThere => Path.Combine(tempFolderPath, "not-there");

        // The page sent with the fields filled in: shown again with its errors, and no run started
        private async Task<string[]> ErrorsOfARefused(string address, Action<IHtmlFormElement> fillIn)
        {
            var form = FormOf(await OpenPage(address));
            fillIn(form);
            var runCount = RunsOfTheWeb.GetAll().Count;
            using var response = await SendForm(form);
            response.StatusCode.Should().Be(HttpStatusCode.OK, "the page should be shown again");
            RunsOfTheWeb.GetAll().Count.Should().Be(runCount, "no run should start");
            return (await PageOf(response)).QuerySelectorAll(".validation-summary-errors li").Select(item => item.TextContent.Trim()).ToArray();
        }

        [TestCaseSource(nameof(CommandsWithPages))]
        public async Task AnEmptyFolderIsRefused(Operation command)
        {
            var errors = await ErrorsOfARefused(AddressOf(command), form => Fill(form, "Folder", ""));

            errors.Should().Contain("Folder is empty!");
        }

        [TestCaseSource(nameof(CommandsWithPages))]
        public async Task AFolderThatIsntThereIsRefused(Operation command)
        {
            var reference = NewFolder("reference");

            var errors = await ErrorsOfARefused(AddressOf(command), form =>
            {
                Fill(form, "Folder", NotThere);
                if (command == Operation.Diff) Fill(form, "ReferenceFolder", reference);
            });

            errors.Should().Equal("Folder doesn't exist!");
        }

        [Test]
        public async Task DiffRefusesAReferenceFolderThatIsntThere()
        {
            var folder = NewFolder("compared");

            var errors = await ErrorsOfARefused("/Diff", form =>
            {
                Fill(form, "Folder", folder);
                Fill(form, "ReferenceFolder", NotThere);
            });

            errors.Should().Equal("Reference folder doesn't exist!");
        }

        // What the page's script asks while the user types a folder, through the handler the field names
        private async Task<string> FolderCheck(Operation command, string field, string folder)
        {
            var handler = PageModelOf(command).GetProperty(field)!.GetCustomAttribute<PageRemoteAttribute>()!.PageHandler;
            var form = FormOf(await OpenPage(AddressOf(command)));
            Fill(form, field, folder);
            using var response = await SendForm(form, handler);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return await response.Content.ReadAsStringAsync();
        }

        [TestCaseSource(nameof(CommandsWithPages))]
        public async Task TheFolderCheckWhileTypingAnswers(Operation command)
        {
            (await FolderCheck(command, "Folder", NewFolder("there"))).Should().Be("true");
            (await FolderCheck(command, "Folder", NotThere)).Should().Be("false");
        }

        [Test]
        public async Task DiffsReferenceFolderCheckWhileTypingAnswers()
        {
            (await FolderCheck(Operation.Diff, "ReferenceFolder", NewFolder("there"))).Should().Be("true");
            (await FolderCheck(Operation.Diff, "ReferenceFolder", NotThere)).Should().Be("false");
        }

        [Test]
        public async Task RenameRefusesAnEmptyPattern()
        {
            var folder = NewFolder("rename");

            var errors = await ErrorsOfARefused("/Rename?config=test-rename", form =>
            {
                Fill(form, "RenameConfig.FilenamePattern", "");
                Fill(form, "Folder", folder);
            });

            errors.Should().Equal("Renaming filename pattern cannot be empty!");
        }

        // Refused by the configuration's own check, while Rename's empty pattern is refused by the setting's attribute
        [Test]
        public async Task ResizeRefusesAMaximumWidthOfZero()
        {
            var folder = NewFolder("resize");

            var errors = await ErrorsOfARefused("/Resize?config=test-resize", form =>
            {
                Fill(form, "ResizeConfig.MaxWidth", "0");
                Fill(form, "Folder", folder);
            });

            errors.Should().Equal("Maximum width must be more than zero!");
        }

        [Test]
        public async Task ImportRefusesAFolderThatIsntDcim()
        {
            var folder = NewFolder("card");

            var errors = await ErrorsOfARefused("/Import?config=test-import", form => Fill(form, "Folder", folder));

            errors.Should().Equal("The given import folder is not a DCIM folder!");
        }

        // A run that works until it's stopped
        private Run RunUntilStopped(Operation command, string folder) => RunsOfTheWeb.Start(command, [folder], false, (reporter, token) => token.WaitHandle.WaitOne());

        private static async Task Stop(Run run)
        {
            run.Stop();
            await run.Task.WaitAsync(TimeSpan.FromMinutes(1));
        }

        [Test]
        public async Task AFolderInsideOneAnotherRunWorksOnIsRefused()
        {
            var folder = NewFolder("busy");
            var inside = NewFolder("busy", "inside");
            var other = RunUntilStopped(Operation.Verify, folder);
            try
            {
                var errors = await ErrorsOfARefused("/Hash", form => Fill(form, "Folder", inside));

                errors.Should().Equal($"The Verify run #{other.Id} is working on {folder}. Wait until it finishes, or stop it.");
            }
            finally { await Stop(other); }
        }

        [Test]
        public async Task ImportIsRefusedWhileAnotherRunWorksInItsDestination()
        {
            var dcim = NewFolder("card", "DCIM");
            var day = NewFolder("destination", "20240517");
            var other = RunUntilStopped(Operation.Hash, day);
            try
            {
                var errors = await ErrorsOfARefused("/Import?config=test-import", form => Fill(form, "Folder", dcim));

                errors.Should().Equal($"The Hash run #{other.Id} is working on {day}. Wait until it finishes, or stop it.");
            }
            finally { await Stop(other); }
        }

        // A setting of the made-up configuration other than the default one's, as the page shows it
        private (string Field, string Saved, string Default) SettingOf(Operation command) => command switch
        {
            Operation.Rename => ("RenameConfig.FilenamePattern", "test_{name}", new RenameConfig().FilenamePattern ?? ""),
            Operation.Resize => ("ResizeConfig.FilenamePattern", "small/{name}", new ResizeConfig().FilenamePattern ?? ""),
            Operation.Convert => ("ConvertConfig.ExtensionCase", ((int)CharacterCasing.upper).ToString(), ((int)new ConvertConfig().ExtensionCase).ToString()),
            Operation.Import => ("ImportConfig.DestRoot", Path.Combine(tempFolderPath, "destination"), new ImportConfig().DestRoot ?? ""),
            _ => throw new ArgumentOutOfRangeException(nameof(command), $"The test has no setting of the {command} page yet.")
        };

        [TestCaseSource(nameof(CommandsWithConfigurations))]
        public async Task AConfigurationIsFoundInOtherCapitals(Operation command)
        {
            var form = FormOf(await OpenPage($"/{command}?config={ConfigurationOf(command).ToUpperInvariant()}"));

            ValueOf(form, "ConfigKey").Should().Be(ConfigurationOf(command));
            var (field, saved, _) = SettingOf(command);
            ValueOf(form, field).Should().Be(saved);
        }

        [TestCaseSource(nameof(CommandsWithConfigurations))]
        public async Task AnUnknownConfigurationGivesTheDefaultOne(Operation command)
        {
            var form = FormOf(await OpenPage($"/{command}?config=not-there"));

            ValueOf(form, "ConfigKey").Should().BeEmpty("the dropdown should show the default configuration");
            var (field, saved, defaultValue) = SettingOf(command);
            defaultValue.Should().NotBe(saved);
            ValueOf(form, field).Should().Be(defaultValue);
        }
    }
}
