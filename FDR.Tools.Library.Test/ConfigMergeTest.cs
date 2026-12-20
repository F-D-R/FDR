using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ConfigMergeTest
    {
        private const string Computer = "NOTEBOOK";
        private const string Renames = nameof(AppConfig.RenameConfigs);
        private const string Imports = nameof(AppConfig.ImportConfigs);
        private const string Variables = nameof(AppConfig.Variables);

        private const string Raw = """{ "FilenamePattern": "RAW/{name}" }""";
        private const string RawChanged = """{ "FilenamePattern": "RAW/{name}_x" }""";
        private const string RawOther = """{ "FilenamePattern": "{name}_raw" }""";
        private const string Plain = """{ "FilenamePattern": "{name}" }""";

        // A configurations file with the rename configurations given
        private static string WithRenames(params (string Name, string Json)[] entries)
        {
            return $$"""{ "FormatVersion": 1, "RenameConfigs": { {{string.Join(", ", entries.Select(entry => $"{JsonConvert.ToString(entry.Name)}: {entry.Json}"))}} } }""";
        }

        private static ConfigMergeOutcome Merge(string local, string lastSynced, string central)
        {
            return ConfigMerge.Merge(JObject.Parse(local), JObject.Parse(lastSynced), JObject.Parse(central), Computer);
        }

        private static List<string> NamesIn(JObject file, string section) => ((JObject)file[section]!).Properties().Select(entry => entry.Name).ToList();

        private static string? PatternOf(JObject file, string name) => (string?)file[Renames]?[name]?["FilenamePattern"];

        private static string WithVariables(string variables, string imports = "{}") => $$"""{ "FormatVersion": 1, "Variables": {{variables}}, "ImportConfigs": {{imports}} }""";

        // Each as name=value, or its name alone without a value
        private static List<string> VariablesIn(JObject file) => ((JObject?)file[Variables])?.Properties().Select(entry => entry.Value.Type == JTokenType.Null ? entry.Name : $"{entry.Name}={entry.Value}").ToList() ?? [];

        [Test]
        public void AChangeOnOneSideIsTakenByBoth()
        {
            var changedHere = Merge(WithRenames(("raw", RawChanged)), WithRenames(("raw", Raw)), WithRenames(("raw", Raw)));
            var changedThere = Merge(WithRenames(("raw", Raw)), WithRenames(("raw", Raw)), WithRenames(("raw", RawChanged)));

            foreach (var outcome in new[] { changedHere, changedThere })
            {
                PatternOf(outcome.Local, "raw").Should().Be("RAW/{name}_x");
                PatternOf(outcome.Central, "raw").Should().Be("RAW/{name}_x");
                outcome.KeptBoth.Should().BeEmpty();
            }
        }

        [Test]
        public void TheSameChangeOnBothSidesIsTakenOnce()
        {
            var here = """{ "FilenamePattern": "RAW/{name}_x", "AdditionalFiles": false }""";
            var there = """{ "AdditionalFiles": false, "FilenamePattern": "RAW/{name}_x" }""";

            var outcome = Merge(WithRenames(("raw", here)), WithRenames(("raw", Raw)), WithRenames(("raw", there)));

            NamesIn(outcome.Central, Renames).Should().Equal("raw");
            NamesIn(outcome.Local, Renames).Should().Equal("raw");
            outcome.KeptBoth.Should().BeEmpty();
        }

        [Test]
        public void DifferentChangesOnBothSidesAreBothKept()
        {
            var outcome = Merge(WithRenames(("raw", RawChanged), ("plain", Plain)), WithRenames(("raw", Raw), ("plain", Plain)), WithRenames(("raw", RawOther), ("plain", Plain)));

            foreach (var file in new[] { outcome.Local, outcome.Central })
            {
                NamesIn(file, Renames).Should().Equal("raw", "raw (NOTEBOOK)", "plain");
                PatternOf(file, "raw").Should().Be("{name}_raw", "the central one keeps the name, so the import configurations using it still have it");
                PatternOf(file, "raw (NOTEBOOK)").Should().Be("RAW/{name}_x");
            }
            outcome.KeptBoth.Should().Equal(new KeptBoth(Renames, "raw", "raw (NOTEBOOK)"));
        }

        [Test]
        public void AnImportConfigurationKeptTwiceGetsTheComputerInItsNameToo()
        {
            static string With(string destRoot) => $$"""{ "FormatVersion": 1, "ImportConfigs": { "card": { "Name": "Card", "DestRoot": "{{destRoot}}" } } }""";

            var outcome = Merge(With("F:/here"), With("F:/photos"), With("F:/there"));

            NamesIn(outcome.Central, Imports).Should().Equal("card", "card (NOTEBOOK)");
            ((string?)outcome.Central[Imports]!["card"]!["Name"]).Should().Be("Card");
            ((string?)outcome.Central[Imports]!["card (NOTEBOOK)"]!["Name"]).Should().Be("Card (NOTEBOOK)");
            ((string?)outcome.Central[Imports]!["card (NOTEBOOK)"]!["DestRoot"]).Should().Be("F:/here");
        }

        [Test]
        public void TheCopyGetsANameThatsFreeInAnyLetterCase()
        {
            var outcome = Merge(WithRenames(("raw", RawChanged)), WithRenames(("raw", Raw)), WithRenames(("raw", RawOther), ("raw (notebook)", Plain)));

            NamesIn(outcome.Central, Renames).Should().Equal("raw", "raw (NOTEBOOK 2)", "raw (notebook)");
            outcome.KeptBoth.Should().Equal(new KeptBoth(Renames, "raw", "raw (NOTEBOOK 2)"));
        }

        [Test]
        public void ANewConfigurationReachesTheOtherSide()
        {
            var outcome = Merge(WithRenames(("raw", Raw), ("small", Plain)), WithRenames(("raw", Raw)), WithRenames(("big", Plain), ("raw", Raw)));

            NamesIn(outcome.Central, Renames).Should().Equal("big", "raw", "small");
            NamesIn(outcome.Local, Renames).Should().Equal("raw", "small", "big");
        }

        // Each file keeps its own order (the user's call): a configuration stays where it stands, a new one comes at the end
        [Test]
        public void EachFileKeepsItsOwnOrder()
        {
            var outcome = Merge(
                WithRenames(("d", Plain), ("y", Plain), ("c", Raw), ("b", Plain), ("a", Plain)),
                WithRenames(("a", Plain), ("b", Plain), ("c", Raw), ("d", Plain)),
                WithRenames(("a", Plain), ("c", RawChanged), ("w", Plain), ("d", Plain), ("x", Plain)));

            NamesIn(outcome.Local, Renames).Should().Equal("d", "y", "c", "a", "w", "x");
            PatternOf(outcome.Local, "c").Should().Be("RAW/{name}_x");
            NamesIn(outcome.Central, Renames).Should().Equal("a", "c", "w", "d", "x", "y");
        }

        [Test]
        public void AConfigurationKeptTwiceStandsWhereThisComputerHasIt()
        {
            var outcome = Merge(WithRenames(("plain", Plain), ("raw", RawChanged)), WithRenames(("raw", Raw), ("plain", Plain)), WithRenames(("raw", RawOther), ("plain", Plain)));

            NamesIn(outcome.Local, Renames).Should().Equal("plain", "raw", "raw (NOTEBOOK)");
            NamesIn(outcome.Central, Renames).Should().Equal("raw", "raw (NOTEBOOK)", "plain");
        }

        [Test]
        public void ANameTakenOnTheOtherSideInOtherCapitalsStandsWhereThisComputerHasIt()
        {
            var outcome = Merge(WithRenames(("plain", Plain), ("Raw", RawChanged)), WithRenames(("plain", Plain)), WithRenames(("raw", RawOther), ("plain", Plain)));

            NamesIn(outcome.Local, Renames).Should().Equal("plain", "raw", "Raw (NOTEBOOK)");
            NamesIn(outcome.Central, Renames).Should().Equal("raw", "plain", "Raw (NOTEBOOK)");
        }

        // A first sync takes the central file as it is, its order too (the user's call)
        [Test]
        public void AJoiningTakesTheCentralFilesOrder()
        {
            var outcome = ConfigMerge.Join(JObject.Parse(WithRenames(("raw", Raw), ("plain", Plain))), JObject.Parse(WithRenames(("plain", Plain), ("raw", Raw), ("big", Plain))), Computer);

            NamesIn(outcome.Local, Renames).Should().Equal("plain", "raw", "big");
        }

        [Test]
        public void TheSameNewConfigurationOnBothSidesIsOneAndDifferentOnesAreBothKept()
        {
            var same = Merge(WithRenames(("raw", Raw)), WithRenames(), WithRenames(("raw", Raw)));
            var different = Merge(WithRenames(("raw", Raw)), WithRenames(), WithRenames(("raw", RawOther)));

            NamesIn(same.Central, Renames).Should().Equal("raw");
            same.KeptBoth.Should().BeEmpty();
            NamesIn(different.Central, Renames).Should().Equal("raw", "raw (NOTEBOOK)");
            different.KeptBoth.Should().Equal(new KeptBoth(Renames, "raw", "raw (NOTEBOOK)"));
        }

        [Test]
        public void ANewNameTakenOnTheOtherSideInOtherCapitalsIsKeptUnderTheComputersName()
        {
            var outcome = Merge(WithRenames(("Raw", RawChanged)), WithRenames(), WithRenames(("raw", RawOther)));

            NamesIn(outcome.Central, Renames).Should().Equal("raw", "Raw (NOTEBOOK)");
            outcome.KeptBoth.Should().Equal(new KeptBoth(Renames, "Raw", "Raw (NOTEBOOK)"));
        }

        // To the pages it's the same name, so the import configuration takes the central one, as when both sides changed it
        [Test]
        public void AnImportConfigurationUsingANameKeptUnderTheComputersNameTakesTheCentralOne()
        {
            var local = """{ "FormatVersion": 1, "RenameConfigs": { "Raw": { "FilenamePattern": "RAW/{name}_x" } }, "ImportConfigs": { "card": { "Name": "Card", "DestRoot": "F:/here", "Actions": [ { "Type": "rename", "Config": "Raw" } ] } } }""";

            var outcome = Merge(local, WithRenames(), WithRenames(("raw", RawOther)));

            foreach (var file in new[] { outcome.Local, outcome.Central })
            {
                NamesIn(file, Renames).Should().Equal("raw", "Raw (NOTEBOOK)");
                ((string?)file[Imports]!["card"]!["Actions"]![0]!["Config"]).Should().Be("raw");
                AppConfig.Parse(file.ToString(), "merged", "The merged file has an error").ImportConfigs.Should().ContainKey("card");
            }
            outcome.DeletesDropped.Should().BeEmpty();
        }

        [Test]
        public void ADeleteOnOneSideIsTakenWhenTheOtherDidntChangeIt()
        {
            var deletedHere = Merge(WithRenames(("raw", Raw)), WithRenames(("raw", Raw), ("plain", Plain)), WithRenames(("raw", Raw), ("plain", Plain)));
            var deletedThere = Merge(WithRenames(("raw", Raw), ("plain", Plain)), WithRenames(("raw", Raw), ("plain", Plain)), WithRenames(("raw", Raw)));

            foreach (var outcome in new[] { deletedHere, deletedThere })
            {
                NamesIn(outcome.Local, Renames).Should().Equal("raw");
                NamesIn(outcome.Central, Renames).Should().Equal("raw");
                outcome.DeletesDropped.Should().BeEmpty();
            }
        }

        [Test]
        public void AChangeWinsOverADelete()
        {
            var deletedHere = Merge(WithRenames(), WithRenames(("raw", Raw)), WithRenames(("raw", RawChanged)));
            var deletedThere = Merge(WithRenames(("raw", RawChanged)), WithRenames(("raw", Raw)), WithRenames());

            foreach (var outcome in new[] { deletedHere, deletedThere })
            {
                PatternOf(outcome.Local, "raw").Should().Be("RAW/{name}_x");
                PatternOf(outcome.Central, "raw").Should().Be("RAW/{name}_x");
            }
        }

        // Another computer deleted the import configurations and their rename configuration, and this one changed the import
        // configurations, which are kept, so their rename configuration is kept too and the merged file loads
        [Test]
        public void ADeleteIsDroppedWhileAnImportConfigurationUsesIt()
        {
            static string With(string? destRoot) => destRoot == null
                ? """{ "FormatVersion": 1, "RenameConfigs": { "plain": { "FilenamePattern": "{name}" } }, "ImportConfigs": {} }"""
                : $$"""{ "FormatVersion": 1, "RenameConfigs": { "raw": { "FilenamePattern": "RAW/{name}" }, "plain": { "FilenamePattern": "{name}" } }, "ImportConfigs": { "card": { "Name": "Card", "DestRoot": "{{destRoot}}", "Actions": [ { "Type": "rename", "Config": "raw" } ] }, "phone": { "Name": "Phone", "DestRoot": "{{destRoot}}", "Actions": [ { "Type": "rename", "Config": "raw" } ] } } }""";

            var outcome = Merge(With("F:/here"), With("F:/photos"), With(null));

            foreach (var file in new[] { outcome.Local, outcome.Central })
            {
                NamesIn(file, Imports).Should().Equal("card", "phone");
                NamesIn(file, Renames).Should().BeEquivalentTo("raw", "plain");
                AppConfig.Parse(file.ToString(), "merged", "The merged file has an error").RenameConfigs.Should().ContainKey("raw");
            }
            outcome.DeletesDropped.Should().ContainSingle().Which.Should().BeEquivalentTo(new DeleteDropped(Renames, "raw", ["card", "phone"]));
        }

        // The rest belongs to the computer: ASP.NET Core's settings (the web's address, its allowed hosts, its logging), the
        // variables' values, the central file's place, the format the program writes; and a newer version's settings are
        // shared by the newer versions
        [Test]
        public void TheComputersOwnSettingsArentShared()
        {
            var local = """{ "FormatVersion": 1, "Variables": { "library": "F:" }, "Kestrel": { "Endpoints": { "Http": { "Url": "http://notebook:5000" } } }, "AllowedHosts": "notebook;localhost", "Logging": { "LogLevel": { "Default": "Debug" } }, "CentralConfigurationsFile": "F:/fdr/configurations.json", "FutureSetting": 2, "FutureConfigs": { "new": { "a": 1 } }, "RenameConfigs": {} }""";
            var lastSynced = """{ "FormatVersion": 1, "Variables": { "library": "/volume2/photo" }, "FutureSetting": 1, "FutureConfigs": {}, "RenameConfigs": {} }""";
            var central = """{ "FormatVersion": 1, "Variables": { "library": "/volume2/photo" }, "Kestrel": { "Endpoints": { "Http": { "Url": "http://desktop:6000" } } }, "AllowedHosts": "desktop;localhost", "Logging": { "LogLevel": { "Default": "Warning" } }, "CentralConfigurationsFile": "G:/fdr/configurations.json", "FutureSetting": 1, "FutureConfigs": {}, "RenameConfigs": { "raw": { "FilenamePattern": "RAW/{name}" } } }""";
            string[] notShared = ["FormatVersion", "Variables", "Kestrel", "AllowedHosts", "Logging", "CentralConfigurationsFile", "FutureSetting", "FutureConfigs"];

            var outcome = Merge(local, lastSynced, central);

            foreach (var name in notShared)
            {
                JToken.DeepEquals(outcome.Local[name], JObject.Parse(local)[name]).Should().BeTrue(name + " stays this computer's own");
                JToken.DeepEquals(outcome.Central[name], JObject.Parse(central)[name]).Should().BeTrue(name + " stays the central file's own");
            }
            NamesIn(outcome.Local, Renames).Should().Equal("raw");

            var withoutThem = Merge(local, lastSynced, """{ "RenameConfigs": {} }""");
            withoutThem.Central.Properties().Select(property => property.Name).Should().Equal("RenameConfigs");
        }

        // Only its name is synced, and the value a computer that hasn't it starts with (the user's call): a folder's full path, as
        // any system writes it, starts without one there, as each computer reaches its folders by its own
        [TestCase("F:", false)]
        [TestCase(@"F:\photos", false)]
        [TestCase("f:/photos", false)]
        [TestCase(@"\\nas\photo", false)]
        [TestCase("//nas/photo", false)]
        [TestCase("/volume2/photo", false)]
        [TestCase("phone", true)]
        [TestCase("photos/2024", true)]
        [TestCase("https://example.com", true)]
        [TestCase("", true)]
        public void AVariableAddedOnOneSideReachesTheOther(string value, bool valueReachesIt)
        {
            var year = WithVariables("""{ "year": "2024" }""");
            var withNew = WithVariables($$"""{ "year": "2024", "new": {{JsonConvert.ToString(value)}} }""");

            var addedHere = Merge(withNew, year, year);
            var addedThere = Merge(year, year, withNew);

            VariablesIn(addedHere.Central).Should().Equal("year=2024", valueReachesIt ? $"new={value}" : "new");
            VariablesIn(addedHere.Local).Should().Equal("year=2024", $"new={value}");
            VariablesIn(addedThere.Local).Should().Equal(["year=2024", $"new={value}"], "a value the central file has is taken as it is");
            addedHere.VariablesWithoutValue.Should().BeEmpty();
            addedThere.VariablesWithoutValue.Should().BeEmpty();
        }

        // The same name in other capitals is the same variable, as the runs fill it in
        [Test]
        public void AVariableWithoutAValueThatReachesThisComputerIsTold()
        {
            var outcome = Merge(WithVariables("""{ "Year": "2024" }"""), """{ "FormatVersion": 1 }""", WithVariables("""{ "library": null, "year": "2023" }"""));

            VariablesIn(outcome.Local).Should().Equal("Year=2024", "library");
            VariablesIn(outcome.Central).Should().Equal("library", "year=2023");
            outcome.VariablesWithoutValue.Should().Equal("library");
        }

        [Test]
        public void AVariablesValueIsntSynced()
        {
            var outcome = Merge(WithVariables("""{ "library": "G:/photos", "year": "2025" }"""), WithVariables("""{ "library": null, "year": "2024" }"""), WithVariables("""{ "library": "/volume2/photo", "year": "2023" }"""));

            VariablesIn(outcome.Local).Should().Equal("library=G:/photos", "year=2025");
            VariablesIn(outcome.Central).Should().Equal("library=/volume2/photo", "year=2023");
        }

        [Test]
        public void AVariableDeletedOnOneSideIsDeletedOnTheOther()
        {
            var both = WithVariables("""{ "library": null, "year": "2024" }""");

            var deletedHere = Merge(WithVariables("""{ "library": "F:" }"""), both, both);
            var deletedThere = Merge(WithVariables("""{ "library": "F:", "year": "2025" }"""), both, WithVariables("""{ "library": null }"""));

            foreach (var outcome in new[] { deletedHere, deletedThere })
            {
                VariablesIn(outcome.Local).Should().Equal("library=F:");
                VariablesIn(outcome.Central).Should().Equal("library");
                outcome.DeletesDropped.Should().BeEmpty();
            }
        }

        // So the merged file loads, e.g. when the import configuration was changed on one side, and deleted with the variable on the
        // other. One deleted with its import configuration is deleted, also where the import configuration was there till now.
        [Test]
        public void AVariableAnImportConfigurationKeptHasIsntDeleted()
        {
            const string card = """{ "card": { "Name": "Card", "DestRoot": "<Year>/card" } }""";
            const string cardChanged = """{ "card": { "Name": "Card", "DestRoot": "<Year>/card2" } }""";
            var both = WithVariables("""{ "library": null, "year": "2024" }""", card);

            var deletedHere = Merge(WithVariables("""{ "library": "F:" }"""), both, WithVariables("""{ "library": null, "year": "2024" }""", cardChanged));
            var deletedThere = Merge(WithVariables("""{ "library": "F:", "year": "2025" }""", cardChanged), both, WithVariables("""{ "library": null }"""));
            var deletedTogether = Merge(WithVariables("""{ "library": "F:" }"""), both, both);

            VariablesIn(deletedHere.Local).Should().Equal("library=F:", "year=2024");
            VariablesIn(deletedHere.Central).Should().Equal("library", "year=2024");
            VariablesIn(deletedThere.Local).Should().Equal("library=F:", "year=2025");
            VariablesIn(deletedThere.Central).Should().Equal("library", "year=2024");
            foreach (var outcome in new[] { deletedHere, deletedThere })
                outcome.DeletesDropped.Should().ContainSingle().Which.Should().BeEquivalentTo(new DeleteDropped(Variables, "year", ["card"]));
            VariablesIn(deletedTogether.Local).Should().Equal("library=F:");
            VariablesIn(deletedTogether.Central).Should().Equal("library");
            deletedTogether.DeletesDropped.Should().BeEmpty();
        }

        [Test]
        public void ASectionAFileHasntIsMergedByItsConfigurations()
        {
            var newOnBothSides = Merge(WithRenames(("small", Plain)), """{ "FormatVersion": 1 }""", WithRenames(("big", Plain)));
            var notCentral = Merge(WithRenames(("small", Plain)), """{ "FormatVersion": 1 }""", """{ "FormatVersion": 1 }""");

            NamesIn(newOnBothSides.Central, Renames).Should().Equal("big", "small");
            NamesIn(newOnBothSides.Local, Renames).Should().Equal("small", "big");
            NamesIn(notCentral.Central, Renames).Should().Equal("small");
        }

        // Which configurations its actions use isn't known, so the whole file's check tells what's wrong with it
        [Test]
        public void AnImportConfigurationThatCantBeReadIsMergedAsItIs()
        {
            static string With(string actions) => $$"""{ "FormatVersion": 1, "ImportConfigs": { "card": { "Name": "Card", "Actions": {{actions}} } } }""";

            var outcome = Merge(With("5"), With("[]"), With("[]"));
            var withAGoneType = Merge(With("""[ { "Type": "move", "Config": "raw" } ]"""), With("[]"), With("[]"));
            var withAnUnknownType = Merge(With("""[ { "Type": "publish", "Config": "raw" } ]"""), With("[]"), With("[]"));

            ((int)outcome.Central[Imports]!["card"]!["Actions"]!).Should().Be(5);
            outcome.DeletesDropped.Should().BeEmpty();
            ((string?)withAGoneType.Central[Imports]!["card"]!["Actions"]![0]!["Type"]).Should().Be("move");
            withAGoneType.DeletesDropped.Should().BeEmpty();
            ((string?)withAnUnknownType.Central[Imports]!["card"]!["Actions"]![0]!["Type"]).Should().Be("publish");
            withAnUnknownType.DeletesDropped.Should().BeEmpty();
        }

        [Test]
        public void ASettingOfAConfigurationThisVersionDoesntKnowIsMergedToo()
        {
            var outcome = Merge(WithRenames(("raw", """{ "FilenamePattern": "RAW/{name}", "Future": 1 }""")), WithRenames(("raw", """{ "FilenamePattern": "RAW/{name}", "Future": 1 }""")), WithRenames(("raw", """{ "FilenamePattern": "RAW/{name}", "Future": 2 }""")));

            foreach (var file in new[] { outcome.Local, outcome.Central })
                ((int?)file[Renames]!["raw"]!["Future"]).Should().Be(2);
            outcome.KeptBoth.Should().BeEmpty();
        }

        [Test]
        public void TheGivenFilesArentChanged()
        {
            static JObject With(string renames, string destRoot) => JObject.Parse($$"""{ "FormatVersion": 1, "RenameConfigs": {{renames}}, "ImportConfigs": { "card": { "Name": "Card", "DestRoot": "{{destRoot}}" } } }""");

            var local = With($$"""{ "raw": {{RawChanged}} }""", "F:/here");
            var lastSynced = With($$"""{ "raw": {{Raw}}, "plain": {{Plain}} }""", "F:/photos");
            var central = With($$"""{ "raw": {{RawOther}} }""", "F:/there");
            var before = new[] { local, lastSynced, central }.Select(file => file.ToString()).ToList();

            ConfigMerge.Merge(local, lastSynced, central, Computer);

            new[] { local, lastSynced, central }.Select(file => file.ToString()).Should().Equal(before);
        }

        private const string RawFolder = nameof(AppConfig.RawFolder);
        private const string JpgFolder = nameof(AppConfig.JpgFolder);

        // A configurations file with the folder settings given, each as written
        private static string WithFolders(string folders) => $$"""{ "FormatVersion": 1{{folders}}, "RenameConfigs": {} }""";

        // As the file writes them; null for one it hasn't
        private static (string? JpgFolder, string? RawFolder) FoldersIn(JObject file) => ((string?)file[JpgFolder], (string?)file[RawFolder]);

        [Test]
        public void AFolderSettingChangedOnOneSideIsTakenByBoth()
        {
            var outcome = Merge(WithFolders(", \"RawFolder\": \"\""), WithFolders(""), WithFolders(", \"JpgFolder\": \"JPG\""));

            FoldersIn(outcome.Local).Should().Be(("JPG", ""));
            FoldersIn(outcome.Central).Should().Be(("JPG", ""));
            outcome.SettingsReplaced.Should().BeEmpty();
        }

        // As a configuration keeps its name there; this computer's is told, as it decides what Cleanup deletes
        [Test]
        public void AFolderSettingChangedOnBothSidesTakesTheCentralOne()
        {
            var differently = Merge(WithFolders(", \"RawFolder\": \"Raws\""), WithFolders(""), WithFolders(", \"RawFolder\": \"\""));
            var alike = Merge(WithFolders(", \"RawFolder\": \"\""), WithFolders(""), WithFolders(", \"RawFolder\": \"\""));

            FoldersIn(differently.Local).Should().Be((null, ""));
            FoldersIn(differently.Central).Should().Be((null, ""));
            differently.SettingsReplaced.Should().Equal(new SettingReplaced(RawFolder, "", "Raws"));
            alike.SettingsReplaced.Should().BeEmpty();
        }

        // A file without the RAW folder's setting has the RAWs in RAW, so it needn't get it
        [Test]
        public void AFolderSettingIsComparedAsTheProgramReadsIt()
        {
            var outcome = Merge(WithFolders(""), WithFolders(", \"JpgFolder\": null"), WithFolders(", \"rawfolder\": \"RAW\", \"JpgFolder\": \"\""));

            outcome.Local.ToString().Should().Be(JObject.Parse(WithFolders("")).ToString());
            outcome.Central.ToString().Should().Be(JObject.Parse(WithFolders(", \"rawfolder\": \"RAW\", \"JpgFolder\": \"\"")).ToString());
            outcome.SettingsReplaced.Should().BeEmpty();
        }

        // Over the one the file has in any letter case
        [Test]
        public void AFolderSettingIsWrittenOverTheOneInTheFile()
        {
            var outcome = Merge(WithFolders(", \"rawfolder\": \"Raws\""), WithFolders(", \"RAWFOLDER\": \"Raws\""), WithFolders(", \"RawFolder\": \"\""));

            outcome.Local.Properties().Select(setting => (setting.Name, setting.Value.ToString())).Should().Contain(("rawfolder", "")).And.NotContain(setting => setting.Name == RawFolder);
        }

        // As the configurations; this computer's own one is told
        [Test]
        public void JoiningTakesTheCentralFilesFolderSettings()
        {
            var outcome = ConfigMerge.Join(JObject.Parse(WithFolders(", \"RawFolder\": \"\", \"JpgFolder\": \"JPG\"")), JObject.Parse(WithFolders(", \"JpgFolder\": \"JPG\"")), Computer);
            var same = ConfigMerge.Join(JObject.Parse(WithFolders(", \"RawFolder\": \"RAW\"")), JObject.Parse(WithFolders("")), Computer);

            FoldersIn(outcome.Local).Should().Be(("JPG", "RAW"));
            FoldersIn(outcome.Central).Should().Be(("JPG", null));
            outcome.SettingsReplaced.Should().Equal(new SettingReplaced(RawFolder, "RAW", ""));
            same.SettingsReplaced.Should().BeEmpty();
            FoldersIn(same.Local).Should().Be((null, "RAW"));
        }

        // A configurations file with Rate's settings given, as written
        private static string WithRate(string rate) => $$"""{ "FormatVersion": 1{{rate}}, "RenameConfigs": {} }""";

        // As the program reads them
        private static RateSettings RateOf(JObject file) => AppConfig.Parse(file.ToString(), "configurations.json", "The configurations file has an error").RateSettings;

        private static (int?, int, int) Of(SharpnessLimits limits) => (limits.TrashBelow, limits.SharpFrom, limits.VerySharpFrom);

        [Test]
        public void ARateSettingChangedOnOneSideIsTakenByBoth()
        {
            var outcome = Merge(WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 85 } }"""), WithRate(""), WithRate(""", "RateSettings": { "SharpnessLimits": { "TrackedEyeFaceOrHead": { "SharpFrom": 340 } } }"""));

            foreach (var file in new[] { outcome.Local, outcome.Central })
                (RateOf(file).Poses.LikenessPercent, Of(RateOf(file).SharpnessLimits.TrackedEyeFaceOrHead)).Should().Be((85, (250, 340, 380)));
            outcome.SettingsReplaced.Should().BeEmpty();
        }

        // As a configuration keeps its name there; this computer's is told, as its change is lost
        [Test]
        public void ARateSettingChangedOnBothSidesTakesTheCentralOne()
        {
            var differently = Merge(WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 85 } }"""), WithRate(""), WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 80 } }"""));
            var alike = Merge(WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 85 } }"""), WithRate(""), WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 85 } }"""));

            RateOf(differently.Local).Poses.LikenessPercent.Should().Be(80);
            RateOf(differently.Central).Poses.LikenessPercent.Should().Be(80);
            differently.SettingsReplaced.Should().Equal(new SettingReplaced("RateSettings.Poses.LikenessPercent", "80", "85"));
            alike.SettingsReplaced.Should().BeEmpty();
        }

        // Each is checked on its own, so both changes are kept
        [Test]
        public void TheSettingsOfAGroupAreMergedEachOnItsOwn()
        {
            var outcome = Merge(WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 85 }, "Movements": { "BestPerMovement": 2 } }"""), WithRate(""),
                WithRate(""", "RateSettings": { "Poses": { "TimeWindowSeconds": 60 }, "Movements": { "ShortestSeconds": 2.5 } }"""));

            foreach (var file in new[] { outcome.Local, outcome.Central })
                (RateOf(file).Poses.LikenessPercent, RateOf(file).Poses.TimeWindowSeconds, RateOf(file).Movements.BestPerMovement, RateOf(file).Movements.ShortestSeconds).Should().Be((85, 60, 2, 2.5));
            outcome.SettingsReplaced.Should().BeEmpty();
        }

        // A limit set's limits are checked together, so one changed on each side could make an error: the set is taken whole
        [Test]
        public void ALimitSetIsMergedWhole()
        {
            var outcome = Merge(WithRate(""", "RateSettings": { "SharpnessLimits": { "TrackedEyeFaceOrHead": { "SharpFrom": 340 } } }"""), WithRate(""),
                WithRate(""", "RateSettings": { "SharpnessLimits": { "TrackedEyeFaceOrHead": { "VerySharpFrom": 335 }, "AutofocusPointsInFocus": { "SharpFrom": 300 } } }"""));

            foreach (var file in new[] { outcome.Local, outcome.Central })
                (Of(RateOf(file).SharpnessLimits.TrackedEyeFaceOrHead), Of(RateOf(file).SharpnessLimits.AutofocusPointsInFocus)).Should().Be(((250, 330, 335), (null, 300, 380)));
            outcome.SettingsReplaced.Should().Equal(new SettingReplaced("RateSettings.SharpnessLimits.TrackedEyeFaceOrHead",
                """{"TrashBelow":250,"SharpFrom":330,"VerySharpFrom":335}""", """{"TrashBelow":250,"SharpFrom":340,"VerySharpFrom":380}"""));
        }

        // A file without a setting has its default, so it needn't get it; in any letter case, a limit set given in part
        [Test]
        public void ARateSettingIsComparedAsTheProgramReadsIt()
        {
            var local = WithRate(""", "ratesettings": { "poses": { "likenesspercent": 85 } }""");
            var central = WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 85 }, "SharpnessLimits": { "TrackedEyeFaceOrHead": { "sharpfrom": 330 } }, "Movements": { "ShortestSeconds": 1.50 } }""");

            var outcome = Merge(local, WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 85 }, "Movements": { "BestPerMovement": 3 } }"""), central);
            var withoutThem = Merge(WithRate(""), WithRate(""", "RateSettings": null"""), WithRate(""", "RateSettings": { "Poses": null, "Movements": {} }"""));

            outcome.Local.ToString().Should().Be(JObject.Parse(local).ToString());
            outcome.Central.ToString().Should().Be(JObject.Parse(central).ToString());
            outcome.SettingsReplaced.Should().BeEmpty();
            withoutThem.Local.ToString().Should().Be(JObject.Parse(WithRate("")).ToString());
            withoutThem.SettingsReplaced.Should().BeEmpty();
        }

        // Over the one the file has in any letter case; a limit set whole, its empty Trash below kept, as it means never Trash
        [Test]
        public void ARateSettingIsWrittenOverTheOneInTheFile()
        {
            var local = WithRate(""", "ratesettings": { "poses": { "likenesspercent": 85 } }""");

            var outcome = Merge(local, local, WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 80 }, "SharpnessLimits": { "TrackedEyeFaceOrHead": { "TrashBelow": null } } }"""));

            outcome.Local["ratesettings"]!.ToString(Formatting.None).Should().Be("""{"poses":{"likenesspercent":80},"SharpnessLimits":{"TrackedEyeFaceOrHead":{"TrashBelow":null,"SharpFrom":330,"VerySharpFrom":380}}}""");
            outcome.Local.Properties().Should().NotContain(setting => setting.Name == nameof(AppConfig.RateSettings));
            Of(RateOf(outcome.Local).SharpnessLimits.TrackedEyeFaceOrHead).Should().Be(((int?)null, 330, 380));
        }

        // A file whose Rate settings or group are empty (null) has them as an object then
        [Test]
        public void ARateSettingIsWrittenIntoAnEmptyGroup()
        {
            var empty = WithRate(""", "RateSettings": null""");
            var emptyGroup = WithRate(""", "RateSettings": { "poses": null }""");

            var outcome = Merge(empty, empty, WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 80 } }"""));
            var intoGroup = Merge(emptyGroup, emptyGroup, WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 80 } }"""));

            outcome.Local[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"Poses":{"LikenessPercent":80}}""");
            intoGroup.Local[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"poses":{"LikenessPercent":80}}""");
        }

        // As the configurations; this computer's own ones are told; a file without Rate's settings gets them
        [Test]
        public void JoiningTakesTheCentralFilesRateSettings()
        {
            var outcome = ConfigMerge.Join(JObject.Parse(WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 85 } }""")), JObject.Parse(WithRate(""", "RateSettings": { "Movements": { "BestPerMovement": 2 } }""")), Computer);
            var without = ConfigMerge.Join(JObject.Parse(WithRate("")), JObject.Parse(WithRate(""", "RateSettings": { "Movements": { "BestPerMovement": 2 } }""")), Computer);
            var same = ConfigMerge.Join(JObject.Parse(WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 90 } }""")), JObject.Parse(WithRate("")), Computer);

            (RateOf(outcome.Local).Poses.LikenessPercent, RateOf(outcome.Local).Movements.BestPerMovement).Should().Be((90, 2));
            outcome.SettingsReplaced.Should().Equal(new SettingReplaced("RateSettings.Poses.LikenessPercent", "90", "85"), new SettingReplaced("RateSettings.Movements.BestPerMovement", "2", "3"));
            without.Local[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"Movements":{"BestPerMovement":2}}""");
            same.SettingsReplaced.Should().BeEmpty();
            same.Local.ToString().Should().Be(JObject.Parse(WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": 90 } }""")).ToString());
        }

        // The list's name is taken as one with the output's other shared settings, its on/off left out: each computer keeps its own,
        // as one may only measure, e.g. a server overnight; turned off here alone, nothing changes
        [Test]
        public void TheCsvListsOnOffStaysEachComputersOwn()
        {
            var nameThere = Merge(WithRate(""", "RateSettings": { "CsvList": { "write": true } }"""), WithRate(""), WithRate(""", "RateSettings": { "CsvList": { "Name": "list.csv" } }"""));
            var offHere = WithRate(""", "RateSettings": { "CsvList": { "Write": false, "Name": "list.csv" } }""");
            var central = WithRate(""", "RateSettings": { "CsvList": { "Name": "list.csv" } }""");
            var turnedOff = Merge(offHere, WithRate(""", "RateSettings": { "CsvList": { "Write": true, "Name": "list.csv" } }"""), central);

            nameThere.Local[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"CsvList":{"write":true,"Name":"list.csv"}}""");
            nameThere.Central[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"CsvList":{"Name":"list.csv"}}""");
            nameThere.SettingsReplaced.Should().BeEmpty();
            turnedOff.Local.ToString().Should().Be(JObject.Parse(offHere).ToString());
            turnedOff.Central.ToString().Should().Be(JObject.Parse(central).ToString());
            turnedOff.SettingsReplaced.Should().BeEmpty();
        }

        // As the file has it, for the check of the merged file to name it
        [Test]
        public void ARateSettingThatCantBeReadIsComparedAsWritten()
        {
            var outcome = Merge(WithRate(""", "RateSettings": { "Poses": { "LikenessPercent": "most" } }"""), WithRate(""), WithRate(""", "RateSettings": { "Movements": { "BestPerMovement": 2 } }"""));

            outcome.Local[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"Poses":{"LikenessPercent":"most"},"Movements":{"BestPerMovement":2}}""");
            outcome.Central[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"Movements":{"BestPerMovement":2},"Poses":{"LikenessPercent":"most"}}""");
        }
    }
}
