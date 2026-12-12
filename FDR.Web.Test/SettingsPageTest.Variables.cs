using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The Variables tab. The page's script sends each changed variable at Save with the value the page loaded, none for a new
    // one or one without a value on this computer, so a variable another program changed meanwhile isn't overwritten.
    public partial class SettingsPageTest
    {
        private const string Variables = nameof(AppConfig.Variables);

        private string Library => Path.Combine(tempFolderPath, "library");

        private string Phone => Path.Combine(tempFolderPath, "phone");

        private string Archive => Path.Combine(tempFolderPath, "archive");

        // "library" with a folder, which the import's destination root has, "phone" with another, and "elsewhere" without a
        // value on this computer, as a central configurations file brings a variable added on another computer (format 2)
        private void WriteTheVariables() => ChangeTheConfigurationsFile(configurations =>
        {
            configurations["FormatVersion"] = 2;
            configurations[Variables] = new JObject { ["library"] = Library, ["phone"] = Phone, ["elsewhere"] = JValue.CreateNull() };
            configurations[Import]!["test-import"]!["DestRoot"] = "<library>/2024";
        });

        private static IHtmlTableRowElement VariableRowOf(IHtmlDocument page, string name) => RowOf(page, Variables, name);

        private static IHtmlInputElement ValueFieldOf(IHtmlTableRowElement row) => (IHtmlInputElement)row.QuerySelector(".settings-value")!;

        // As the script sends it: the value the page loaded, none for one without a value
        private static object VariableChangeOf(IHtmlDocument page, string name, string? value)
        {
            var row = VariableRowOf(page, name);
            return new { Name = name, Value = value, LoadedValue = row.ClassList.Contains("settings-without-value") ? null : row.GetAttribute("data-loaded"), New = false };
        }

        private static object NewVariable(string name, string value) => new { Name = name, Value = value, LoadedValue = (string?)null, New = true };

        private Dictionary<string, string?> VariablesInTheFile() => ((JObject)TheConfigurationsFile[Variables]!).Properties().ToDictionary(variable => variable.Name, variable => (string?)variable.Value);

        private Dictionary<string, string?> VariablesWritten => new() { ["library"] = Library, ["phone"] = Phone, ["elsewhere"] = null };

        [Test]
        public async Task TheTabListsTheVariablesWithTheirValues()
        {
            WriteTheVariables();

            var page = await OpenPage(Address);

            NamesListedOn(page, Variables).Should().Equal("library", "phone", "elsewhere");
            foreach (var (name, value) in VariablesWritten)
            {
                var row = VariableRowOf(page, name);
                var field = ValueFieldOf(row);
                field.Value.Should().Be(value ?? "", name);
                row.ClassList.Contains("settings-without-value").Should().Be(value == null, name);
                field.Placeholder.Should().Be(value == null ? "No value on this computer yet" : null, name);
            }
            page.QuerySelector("#variables .settings-none")!.ClassList.Contains("d-none").Should().BeTrue();
        }

        [Test]
        public async Task ATabWithoutVariablesSaysSo()
        {
            var page = await OpenPage(Address);

            page.GetElementById("VariablesTable")!.ClassList.Contains("d-none").Should().BeTrue();
            var none = page.QuerySelector("#variables .settings-none")!;
            none.ClassList.Contains("d-none").Should().BeFalse();
            none.TextContent.Should().Be("No variables yet.");
        }

        // Also the first, into a file without variables
        [TestCase(true)]
        [TestCase(false)]
        public async Task SaveAddsAVariableAfterTheOthers(bool withOthers)
        {
            if (withOthers) WriteTheVariables();
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Variables.Add(NewVariable("archive", Archive));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            var expected = withOthers ? VariablesWritten : new Dictionary<string, string?>();
            expected["archive"] = Archive;
            VariablesInTheFile().Should().Equal(expected);
            VariablesInTheFile().Keys.Should().Equal(expected.Keys);
            NamesListedOn(after, Variables).Should().Equal(expected.Keys);
        }

        // Also one without a value on this computer gets one; the others stay as they are
        [TestCase("library")]
        [TestCase("elsewhere")]
        public async Task SaveWritesAVariablesNewValue(string name)
        {
            WriteTheVariables();
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Variables.Add(VariableChangeOf(page, name, Archive));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            var expected = VariablesWritten;
            expected[name] = Archive;
            VariablesInTheFile().Should().Equal(expected);
            ValueFieldOf(VariableRowOf(after, name)).Value.Should().Be(Archive);
        }

        // As no value on this computer, not as an empty text, with which a run filled <library>/2024 in as /2024; a new variable
        // left empty too
        [TestCase("")]
        [TestCase("   ")]
        public async Task AValueEmptiedIsSavedAsNoValue(string value)
        {
            WriteTheVariables();
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Variables.Add(VariableChangeOf(page, "library", value));
            changes.Variables.Add(NewVariable("archive", value));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            var expected = VariablesWritten;
            expected["library"] = null;
            expected["archive"] = null;
            VariablesInTheFile().Should().Equal(expected);
            foreach (var name in new[] { "library", "archive" })
            {
                TheConfigurationsFile[Variables]![name]!.Type.Should().Be(JTokenType.Null, name);
                VariableRowOf(after, name).ClassList.Contains("settings-without-value").Should().BeTrue(name);
                ValueFieldOf(VariableRowOf(after, name)).Placeholder.Should().Be("No value on this computer yet", name);
            }
        }

        // E.g. one saved so before: shown as one without a value, and given one
        [TestCase("")]
        [TestCase("   ")]
        public async Task AnEmptyValueInTheFileIsShownAsNoValue(string value)
        {
            WriteTheVariables();
            ChangeTheConfigurationsFile(configurations => configurations[Variables]!["library"] = value);

            var page = await OpenPage(Address);

            var row = VariableRowOf(page, "library");
            row.ClassList.Contains("settings-without-value").Should().BeTrue();
            ValueFieldOf(row).Placeholder.Should().Be("No value on this computer yet");
            var changes = new PageChanges();
            changes.Variables.Add(VariableChangeOf(page, "library", Archive));
            var after = await Save(page, changes);
            MessagesOf(after).Should().Equal(Saved);
            VariablesInTheFile()["library"].Should().Be(Archive);
        }

        [TestCase("phone")]
        [TestCase("elsewhere")]
        public async Task SaveDeletesAVariableNoImportUses(string name)
        {
            WriteTheVariables();
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Variables.Add(VariableChangeOf(page, name, null));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            var expected = VariablesWritten;
            expected.Remove(name);
            VariablesInTheFile().Should().Equal(expected);
            NamesListedOn(after, Variables).Should().Equal(expected.Keys);
        }

        // It needs no delete
        [Test]
        public async Task AVariableDeletedMeanwhileIsDeletedWithoutAnError()
        {
            WriteTheVariables();
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Variables.Add(VariableChangeOf(page, "phone", null));
            ChangeTheConfigurationsFile(configurations => ((JObject)configurations[Variables]!).Remove("phone"));

            var after = await Save(page, changes);

            ErrorsOf(after).Should().BeEmpty();
            MessagesOf(after).Should().Equal(Saved);
            VariablesInTheFile().Keys.Should().Equal("library", "elsewhere");
        }

        [Test]
        public async Task AVariableAnImportUsesIsntDeleted()
        {
            WriteTheVariables();
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Variables.Add(VariableChangeOf(page, "library", null));

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal("Nothing was saved. The variable \"library\" can't be deleted, as the import configuration \"test-import\" uses it.");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        [Test]
        public async Task AVariableIsDeletedWithTheImportThatUsesIt()
        {
            WriteTheVariables();
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Variables.Add(VariableChangeOf(page, "library", null));
            changes.Deletes.Add(DeleteOf(page, Import, "test-import"));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            VariablesInTheFile().Keys.Should().Equal("phone", "elsewhere");
            NamesInTheFile(Import).Should().BeEmpty();
        }

        // The page's script refuses them while they're typed; the file's check is what's left for changes sent without it
        [TestCase("my library", "Variables \"my library\": A variable's name has only letters, digits, \"-\" and \"_\".")]
        [TestCase("<archive>", "Variables \"<archive>\": A variable's name has only letters, digits, \"-\" and \"_\".")]
        public async Task ANewVariableWithANameThatBreaksTheRuleIsntSaved(string name, string error)
        {
            WriteTheVariables();
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Variables.Add(NewVariable(name, Archive));

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal($"The changes couldn't be saved: With the changes, the configurations file {ConfigurationsFilePath} would have an error in {error}");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // Only a broken page sends them, so the library's own wording reaches the page
        [Test]
        public async Task TwoNewVariablesWithOneNameArentSaved()
        {
            WriteTheVariables();
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Variables.Add(NewVariable("archive", Archive));
            changes.Variables.Add(NewVariable("ARCHIVE", Phone));

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal("The changes couldn't be saved: A save can change a variable only once, in any letter case. (Parameter 'variables')");
            MessagesOf(after).Should().BeEmpty();
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // What the page did, and what another program did to the file after the page loaded it
        private static readonly Dictionary<string, (Func<SettingsPageTest, IHtmlDocument, object> Change, Action<JObject> Meanwhile, string What)> VariablesChangedMeanwhile = new()
        {
            ["a changed one changed"] = ((test, page) => VariableChangeOf(page, "library", test.Archive),
                configurations => configurations[Variables]!["library"] = "D:/theirs", "changed the variable \"library\""),
            ["a changed one deleted"] = ((test, page) => VariableChangeOf(page, "phone", test.Archive),
                configurations => ((JObject)configurations[Variables]!).Remove("phone"), "changed the variable \"phone\""),
            ["a deleted one changed"] = ((test, page) => VariableChangeOf(page, "phone", null),
                configurations => configurations[Variables]!["phone"] = "D:/theirs", "changed the variable \"phone\""),
            ["one without a value given one"] = ((test, page) => VariableChangeOf(page, "elsewhere", test.Archive),
                configurations => configurations[Variables]!["elsewhere"] = "D:/theirs", "changed the variable \"elsewhere\""),
            ["a new one's name taken"] = ((test, page) => NewVariable("archive", test.Archive),
                configurations => configurations[Variables]!["archive"] = "D:/theirs", "took the name \"archive\" for a variable"),
            ["a new one's name taken in other capitals"] = ((test, page) => NewVariable("archive", test.Archive),
                configurations => configurations[Variables]!["Archive"] = "D:/theirs", "took the name \"archive\" for a variable"),
        };

        [TestCase("a changed one changed")]
        [TestCase("a changed one deleted")]
        [TestCase("a deleted one changed")]
        [TestCase("one without a value given one")]
        [TestCase("a new one's name taken")]
        [TestCase("a new one's name taken in other capitals")]
        public async Task NoVariableIsSavedOverWhatAnotherProgramChangedMeanwhile(string what)
        {
            var (change, meanwhile, text) = VariablesChangedMeanwhile[what];
            WriteTheVariables();
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Variables.Add(change(this, page));
            ChangeTheConfigurationsFile(meanwhile);
            var theirs = File.ReadAllText(ConfigurationsFilePath);

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal($"Nothing was saved, as another program meanwhile {text}. {MakeThemAgain}");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(theirs);
            NamesListedOn(after, Variables).Should().Equal(VariablesInTheFile().Keys, "the page shows the file as it is now");
        }

        [Test]
        public async Task SaveWritesTheOrderOfTheVariables()
        {
            WriteTheVariables();
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Orders.Add(OrderOf(page, Variables, "elsewhere", "library", "phone"));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            VariablesInTheFile().Should().Equal(VariablesWritten);
            VariablesInTheFile().Keys.Should().Equal("elsewhere", "library", "phone");
            NamesListedOn(after, Variables).Should().Equal("elsewhere", "library", "phone");
        }

        [Test]
        public async Task NoVariableIsSavedOverAnOrderAnotherProgramChangedMeanwhile()
        {
            WriteTheVariables();
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Orders.Add(OrderOf(page, Variables, "elsewhere", "library", "phone"));
            ChangeTheConfigurationsFile(configurations => configurations[Variables] = new JObject(((JObject)configurations[Variables]!).Properties().Reverse()));
            var theirs = File.ReadAllText(ConfigurationsFilePath);

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal($"Nothing was saved, as another program meanwhile changed the order of the variables. {MakeThemAgain}");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(theirs);
            NamesListedOn(after, Variables).Should().Equal("elsewhere", "phone", "library");
        }
    }
}
