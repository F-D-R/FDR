using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library
{
    public enum ConfigSyncType { NotSet, UpToDate, Synced, Created, Joined, Unreachable, Failed }

    // What a sync did, for its messages: what the merge kept twice and which deletes it dropped, the variables this computer got
    // without a value, the copy of this computer's configurations a joining kept, or why the central file wasn't used
    public sealed record ConfigSyncOutcome(ConfigSyncType Type, string? CentralPath, List<KeptBoth> KeptBoth, List<DeleteDropped> DeletesDropped, string? OwnCopyPath, string? Error)
    {
        public List<string> VariablesWithoutValue { get; init; } = [];

        public List<FolderSettingReplaced> FolderSettingsReplaced { get; init; } = [];

        public List<RateSettingReplaced> RateSettingsReplaced { get; init; } = [];
    }

    // What a run or a page tells of a sync
    public sealed record ConfigSyncMessage(MessageType Type, string Text);

    internal sealed record CentralLook(bool FolderExists, bool FileExists, DateTime WriteTime, long Length, bool IsFolder = false);

    public enum CentralPlaceType { NotSet, Error, Existing, Missing, Unreachable }

    // What the General tab tells of a central file's place while it's typed: why it can't be one, or a file there, which a save
    // joins, none there, which the sync makes, or a place that can't be reached now, with the reason
    public sealed record CentralPlace(CentralPlaceType Type, string? Text);

    // Shares the configurations of this computer's configurations file with a central file, e.g. on the NAS, which other
    // computers share them with. The local file stays the one every run and page reads.
    public static class ConfigSync
    {
        public const string CentralFileSetting = "CentralConfigurationsFile";

        // The look at the central file is given up after it, as a network path that can't be reached can keep Windows waiting
        // for tens of seconds
        public static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(1);

        // No look for a while after one given up, so the command line's next runs don't wait either
        public static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);

        // In the central file's copy: which central file it is, and its date and size as written, which a look compares
        private const string LastSyncSetting = "LastSync";

        // The central file as of the last sync, which tells which side changed what
        public static string LastSyncedPathOf(string path) => path + ".central";

        // There while no look is made, saying until when and why
        public static string UnreachablePathOf(string path) => path + ".unreachable";

        // Beside the file and named after it, e.g. configurations.own.json, then configurations.own 2.json
        internal static string OwnCopyPathOf(string path)
        {
            var start = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + ".own");
            var extension = Path.GetExtension(path);
            var copyPath = start + extension;
            for (var number = 2; File.Exists(copyPath); number++) copyPath = $"{start} {number}{extension}";
            return copyPath;
        }

        public static ConfigSyncOutcome Run(string localPath)
        {
            return Run(localPath, Environment.MachineName, TimeLimit, Pause, LookAt);
        }

        internal static ConfigSyncOutcome Run(string localPath, string computer, TimeSpan timeLimit, TimeSpan pause, Func<string, CentralLook> look)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
            localPath = Path.GetFullPath(localPath);
            JObject local;
            try
            {
                local = ConfigService.ReadWhenNotBusy(localPath, ConfigService.ParseFile);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return Failed(null, error.Message);
            }
            if (SettingOf(local) is not string centralPath)
                return new ConfigSyncOutcome(ConfigSyncType.NotSet, null, [], [], null, null);
            if (SettingErrorOf(centralPath, localPath) is string settingError)
                return Failed(centralPath, settingError);
            centralPath = Path.GetFullPath(centralPath);

            var unreachablePath = UnreachablePathOf(localPath);
            if (NoteOn(unreachablePath, centralPath) is { } note && note.LookAgain > DateTime.UtcNow)
                return Unreachable(centralPath, note.Reason);
            var (seen, reason) = Look(centralPath, timeLimit, look);
            if (seen == null) return NoteUnreachable(unreachablePath, centralPath, pause, reason!);
            if (seen.IsFolder) return Failed(centralPath, FolderErrorOf(centralPath));

            try
            {
                File.Delete(unreachablePath);
                var lastSynced = LastSyncedWith(LastSyncedPathOf(localPath), centralPath);
                if (lastSynced != null && seen.FileExists && IsAsWritten(lastSynced, seen.WriteTime, seen.Length) && HaveTheSameConfigurations(local, lastSynced) && HaveTheSameVariables(local, lastSynced) && HaveTheSameFolderSettings(local, lastSynced)
                    && HaveTheSameRateSettings(local, lastSynced))
                    return new ConfigSyncOutcome(ConfigSyncType.UpToDate, centralPath, [], [], null, null);
                using var localLock = ConfigLock.Take(localPath, ConfigLock.LeftoverAge);
                using var centralLock = ConfigLock.Take(centralPath, ConfigLock.LeftoverAge);
                return SyncUnderLocks(localPath, centralPath, computer, localLock, centralLock);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return Failed(centralPath, error.Message);
            }
        }

        // Each file read again under its lock, as a save may have come meanwhile
        private static ConfigSyncOutcome SyncUnderLocks(string localPath, string centralPath, string computer, ConfigLock localLock, ConfigLock centralLock)
        {
            var local = ConfigService.ParseFile(localPath);
            // A newer version's configurations may mean something else to the other computers' versions
            var formatVersion = AppConfig.FormatVersionOf(ConfigService.TextOf(local), localPath, AppConfig.ErrorStartOf(localPath));
            var lastSyncedPath = LastSyncedPathOf(localPath);
            if (!File.Exists(centralPath))
            {
                // Only the configurations, the variables' starting values, and the folder settings and Rate's settings that aren't
                // their defaults, in this computer's format, or the one they need
                var created = new JObject(new JProperty("FormatVersion", formatVersion));
                if (ConfigMerge.StartingVariablesOf(local) is JObject variables) created.Add(nameof(AppConfig.Variables), variables);
                foreach (var section in local.Properties().Where(setting => AppConfig.Sections.Contains(setting.Name, StringComparer.OrdinalIgnoreCase)))
                    created.Add(section.Name, section.Value.DeepClone());
                foreach (var folderSetting in AppConfig.FolderSettings)
                    if (AppConfig.FolderSettingOf(local, folderSetting) is var value && value != AppConfig.DefaultOf(folderSetting)) created.Add(folderSetting, value);
                foreach (var rateSetting in RateSettings.Shared)
                    if (RateSettings.SettingOf(local, rateSetting) is var value && !JToken.DeepEquals(value, RateSettings.DefaultOf(rateSetting))) RateSettings.SetSettingInto(created, rateSetting, value);
                AppConfig.RaiseFormatVersion(created);
                CheckAsThisComputerReadsIt(created, local, centralPath, $"Made of this computer's configurations, the central configurations file {centralPath} would have an error");
                ConfigService.WriteUnderLock(ConfigService.TextOf(created), centralPath, centralLock, true);
                WriteLastSynced(lastSyncedPath, created, centralPath);
                return new ConfigSyncOutcome(ConfigSyncType.Created, centralPath, [], [], null, null);
            }

            var centralErrorStart = $"The central configurations file {centralPath} has an error";
            var central = ConfigService.ParseFile(centralPath, centralErrorStart);
            CheckAsThisComputerReadsIt(central, local, centralPath, centralErrorStart);
            var lastSynced = LastSyncedWith(lastSyncedPath, centralPath);
            var localErrorStart = $"With the central configurations, the configurations file {localPath} would have an error";
            if (lastSynced == null)
            {
                // Taken as it is, its variables too: merged without a base, a new install's initial configurations would look new
                // and bring back to the central file what was deleted there. Only a variable its import configurations have and it
                // hasn't, e.g. in a central file made before the variables were synced, goes into it.
                var joining = ConfigMerge.Join(local, central, computer);
                var (joined, joinedCentral) = (joining.Local, joining.Central);
                AppConfig.RaiseFormatVersion(joined);
                AppConfig.RaiseFormatVersion(joinedCentral);
                AppConfig.Parse(ConfigService.TextOf(joined), localPath, localErrorStart);
                CheckAsThisComputerReadsIt(joinedCentral, joined, centralPath, $"With this computer's configurations, the central configurations file {centralPath} would have an error");
                string? ownCopyPath = null;
                if (!JToken.DeepEquals(local, joined) || !HaveTheSameOrder(local, joined))
                {
                    if (!HaveTheSameConfigurations(local, joined) || !HasTheVariablesOf(joined, local))
                    {
                        ownCopyPath = OwnCopyPathOf(localPath);
                        File.Copy(localPath, ownCopyPath);
                    }
                    ConfigService.WriteUnderLock(ConfigService.TextOf(joined), localPath, localLock, false);
                }
                if (!JToken.DeepEquals(central, joinedCentral)) ConfigService.WriteUnderLock(ConfigService.TextOf(joinedCentral), centralPath, centralLock, true);
                // Brought back, the file before it would take every central configuration it hasn't for one deleted here; one that
                // can't be loaded can't, e.g. the file with the error that bringing back kept
                var backupPath = ConfigService.BackupPathOf(localPath);
                if (File.Exists(backupPath) && CanBeLoaded(backupPath)) File.Delete(backupPath);
                WriteLastSynced(lastSyncedPath, joinedCentral, centralPath);
                return new ConfigSyncOutcome(ConfigSyncType.Joined, centralPath, [], [], ownCopyPath, null) { VariablesWithoutValue = joining.VariablesWithoutValue, FolderSettingsReplaced = joining.FolderSettingsReplaced, RateSettingsReplaced = joining.RateSettingsReplaced };
            }

            var merged = ConfigMerge.Merge(local, lastSynced, central, computer);
            AppConfig.RaiseFormatVersion(merged.Local);
            AppConfig.RaiseFormatVersion(merged.Central);
            AppConfig.Parse(ConfigService.TextOf(merged.Local), localPath, localErrorStart);
            CheckAsThisComputerReadsIt(merged.Central, merged.Local, centralPath, $"With this computer's configurations, the central configurations file {centralPath} would have an error");
            var localChanged = !JToken.DeepEquals(merged.Local, local);
            var centralChanged = !JToken.DeepEquals(merged.Central, central);
            // This computer's file first: if writing the central file fails then, the next sync takes the changes for this
            // computer's own, rather than taking the old ones here for changes
            if (localChanged) ConfigService.WriteUnderLock(ConfigService.TextOf(merged.Local), localPath, localLock, true);
            if (centralChanged) ConfigService.WriteUnderLock(ConfigService.TextOf(merged.Central), centralPath, centralLock, true);
            WriteLastSynced(lastSyncedPath, merged.Central, centralPath);
            return new ConfigSyncOutcome(localChanged || centralChanged ? ConfigSyncType.Synced : ConfigSyncType.UpToDate, centralPath, merged.KeptBoth, merged.DeletesDropped, null, null) { VariablesWithoutValue = merged.VariablesWithoutValue, FolderSettingsReplaced = merged.FolderSettingsReplaced, RateSettingsReplaced = merged.RateSettingsReplaced };
        }

        private static bool CanBeLoaded(string path)
        {
            try
            {
                AppConfig.Parse(ConfigService.TextOf(File.ReadAllBytes(path)), path, AppConfig.ErrorStartOf(path));
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        // As written, without the spaces around it; null without one
        internal static string? SettingOf(JObject file)
        {
            return (file.GetValue(CentralFileSetting, StringComparison.OrdinalIgnoreCase) as JValue)?.Value is string setting && !string.IsNullOrWhiteSpace(setting) ? setting.Trim() : null;
        }

        // In any letter case, as it's read; a new one after the format version
        internal static void SetInto(JObject file, string? setting)
        {
            var property = file.Properties().FirstOrDefault(found => string.Equals(found.Name, CentralFileSetting, StringComparison.OrdinalIgnoreCase));
            if (setting == null)
                property?.Remove();
            else if (property != null)
                property.Value = setting;
            else if (file.Property("FormatVersion") is JProperty formatVersion)
                formatVersion.AddAfterSelf(new JProperty(CentralFileSetting, setting));
            else
                file.AddFirst(new JProperty(CentralFileSetting, setting));
        }

        // Without a look at it, so it never waits for the NAS
        public static string? SettingErrorOf(string setting, string localPath)
        {
            ArgumentNullException.ThrowIfNull(setting);
            ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
            var centralPath = setting.Trim();
            if (!Path.IsPathFullyQualified(centralPath)) return $"The central configurations file \"{centralPath}\" isn't a full path: write it with its drive or share.";
            if (Path.EndsInDirectorySeparator(centralPath)) return FolderErrorOf(centralPath);
            localPath = Path.GetFullPath(localPath);
            if (ConfigService.PathsAreSame(Path.GetFullPath(centralPath), localPath)) return $"The central configurations file can't be this computer's own configurations file, {localPath}.";
            return null;
        }

        private static string FolderErrorOf(string centralPath)
        {
            var folderPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(centralPath));
            return $"{folderPath} is a folder, but it has to be the central configurations file itself, e.g. {Path.Combine(folderPath, ConfigService.FileName)}.";
        }

        // Once another central file is named, or none: naming one again joins it, as a merge with it as of the earlier sync would
        // take everything changed here since for this computer's changes (the user's call)
        internal static void ForgetLastSync(string localPath)
        {
            File.Delete(LastSyncedPathOf(localPath));
            File.Delete(UnreachablePathOf(localPath));
        }

        public static CentralPlace PlaceOf(string? setting, string localPath) => PlaceOf(setting, localPath, TimeLimit, LookAt);

        // Only a look, so no note keeps the sync's looks away
        internal static CentralPlace PlaceOf(string? setting, string localPath, TimeSpan timeLimit, Func<string, CentralLook> look)
        {
            if (string.IsNullOrWhiteSpace(setting)) return new(CentralPlaceType.NotSet, null);
            if (SettingErrorOf(setting, localPath) is string error) return new(CentralPlaceType.Error, error);
            var centralPath = Path.GetFullPath(setting.Trim());
            var (seen, reason) = Look(centralPath, timeLimit, look);
            if (seen == null) return new(CentralPlaceType.Unreachable, reason);
            if (seen.IsFolder) return new(CentralPlaceType.Error, FolderErrorOf(centralPath));
            return new(seen.FileExists ? CentralPlaceType.Existing : CentralPlaceType.Missing, null);
        }

        // Null with the reason when it can't be reached. On a thread of its own, so busy pool threads don't count against the
        // time limit.
        private static (CentralLook? Seen, string? Reason) Look(string centralPath, TimeSpan timeLimit, Func<string, CentralLook> look)
        {
            CentralLook seen;
            try
            {
                var looking = Task.Factory.StartNew(() => look(centralPath), TaskCreationOptions.LongRunning);
                if (!looking.Wait(timeLimit)) return (null, $"it didn't answer within {timeLimit.TotalSeconds:0.#} s");
                seen = looking.Result;
            }
            catch (AggregateException error)
            {
                return (null, error.InnerException?.Message ?? error.Message);
            }
            if (!seen.FolderExists && !seen.IsFolder) return (null, $"the folder {Path.GetDirectoryName(centralPath)} isn't there");
            return (seen, null);
        }

        internal static CentralLook LookAt(string centralPath)
        {
            var file = new FileInfo(centralPath);
            if (file.Exists) return new CentralLook(true, true, file.LastWriteTimeUtc, file.Length);
            return new CentralLook(Directory.Exists(file.DirectoryName), false, default, 0, Directory.Exists(centralPath));
        }

        // With the values this computer fills in: its own, else the central file's, which a sync gives it with the variable
        private static void CheckAsThisComputerReadsIt(JObject central, JObject local, string centralPath, string errorStart)
        {
            var checkedFile = (JObject)central.DeepClone();
            var variables = new JObject();
            foreach (var setting in checkedFile.Properties().Where(setting => string.Equals(setting.Name, nameof(AppConfig.Variables), StringComparison.OrdinalIgnoreCase)).ToList())
            {
                if (setting.Value is JObject centralVariables)
                    foreach (var variable in centralVariables.Properties()) variables[variable.Name] = variable.Value.DeepClone();
                setting.Remove();
            }
            if (local.GetValue(nameof(AppConfig.Variables), StringComparison.OrdinalIgnoreCase) is JObject localVariables)
                foreach (var variable in localVariables.Properties())
                {
                    variables.Properties().FirstOrDefault(other => string.Equals(other.Name, variable.Name, StringComparison.OrdinalIgnoreCase))?.Remove();
                    variables.Add(variable.Name, variable.Value.DeepClone());
                }
            checkedFile[nameof(AppConfig.Variables)] = variables;
            AppConfig.Parse(ConfigService.TextOf(checkedFile), centralPath, errorStart);
        }

        private static bool HaveTheSameConfigurations(JObject file, JObject other)
        {
            return AppConfig.Sections.All(section => JToken.DeepEquals(SectionOf(file, section), SectionOf(other, section)));
            static JObject SectionOf(JObject file, string section) => file.GetValue(section, StringComparison.OrdinalIgnoreCase) as JObject ?? new JObject();
        }

        // Configurations compare the same in any order, but a joining takes the central file's
        private static bool HaveTheSameOrder(JObject file, JObject other)
        {
            return AppConfig.Sections.All(section => NamesIn(file, section).SequenceEqual(NamesIn(other, section)));
            static IEnumerable<string> NamesIn(JObject file, string section) => (file.GetValue(section, StringComparison.OrdinalIgnoreCase) as JObject)?.Properties().Select(config => config.Name) ?? [];
        }

        private static bool HaveTheSameRateSettings(JObject file, JObject other) => RateSettings.Shared.All(setting => JToken.DeepEquals(RateSettings.SettingOf(file, setting), RateSettings.SettingOf(other, setting)));

        private static bool HaveTheSameFolderSettings(JObject file, JObject other) => AppConfig.FolderSettings.All(setting => AppConfig.FolderSettingOf(file, setting) == AppConfig.FolderSettingOf(other, setting));

        // Only the variables' names are synced
        private static bool HaveTheSameVariables(JObject file, JObject other) => HasTheVariablesOf(file, other) && HasTheVariablesOf(other, file);

        private static bool HasTheVariablesOf(JObject file, JObject other)
        {
            var names = NamesOf(file);
            return NamesOf(other).All(names.Contains);
            static HashSet<string> NamesOf(JObject file) => new((file.GetValue(nameof(AppConfig.Variables), StringComparison.OrdinalIgnoreCase) as JObject)?.Properties().Select(variable => variable.Name) ?? [], StringComparer.OrdinalIgnoreCase);
        }

        // Null without one, or with one of another central file, e.g. after the setting changed
        private static JObject? LastSyncedWith(string lastSyncedPath, string centralPath)
        {
            if (!File.Exists(lastSyncedPath)) return null;
            try
            {
                var lastSynced = ConfigService.ParseFile(lastSyncedPath);
                return (lastSynced[LastSyncSetting]?[CentralFileSetting] as JValue)?.Value is string path && ConfigService.PathsAreSame(path, centralPath) ? lastSynced : null;
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }

        private static bool IsAsWritten(JObject lastSynced, DateTime writeTime, long length)
        {
            return (DateTime?)lastSynced[LastSyncSetting]?["WriteTime"] == writeTime && (long?)lastSynced[LastSyncSetting]?["Length"] == length;
        }

        // With the central file's date and size as read or written under its lock
        private static void WriteLastSynced(string lastSyncedPath, JObject central, string centralPath)
        {
            var written = new FileInfo(centralPath);
            var lastSynced = (JObject)central.DeepClone();
            lastSynced[LastSyncSetting] = new JObject() { [CentralFileSetting] = centralPath, ["WriteTime"] = written.LastWriteTimeUtc, ["Length"] = written.Length };
            var temporaryPath = lastSyncedPath + ".tmp";
            File.WriteAllText(temporaryPath, ConfigService.TextOf(lastSynced), new UTF8Encoding(false));
            ConfigService.MoveOver(temporaryPath, lastSyncedPath);
        }

        // A note on another central file, or one no sync wrote, e.g. edited by hand, is none
        private static (DateTime LookAgain, string? Reason)? NoteOn(string unreachablePath, string centralPath)
        {
            try
            {
                var note = JObject.Parse(File.ReadAllText(unreachablePath));
                if ((note[CentralFileSetting] as JValue)?.Value is not string path || !ConfigService.PathsAreSame(path, centralPath)) return null;
                if ((note["LookAgain"] as JValue)?.Value is not DateTime lookAgain) return null;
                return (lookAgain, (note["Reason"] as JValue)?.Value as string);
            }
            catch (Exception error) when (error is IOException or Newtonsoft.Json.JsonException)
            {
                return null;
            }
        }

        private static ConfigSyncOutcome NoteUnreachable(string unreachablePath, string centralPath, TimeSpan pause, string reason)
        {
            var now = DateTime.UtcNow;
            var note = new JObject() { [CentralFileSetting] = centralPath, ["Looked"] = now, ["LookAgain"] = now + pause, ["Reason"] = reason };
            try
            {
                File.WriteAllText(unreachablePath, note.ToString(), new UTF8Encoding(false));
            }
            catch (IOException)
            {
                // Then simply no pause
            }
            return Unreachable(centralPath, reason);
        }

        private static ConfigSyncOutcome Unreachable(string centralPath, string? reason)
        {
            return new ConfigSyncOutcome(ConfigSyncType.Unreachable, centralPath, [], [], null, $"The central configurations file {centralPath} couldn't be reached: {reason}.");
        }

        private static ConfigSyncOutcome Failed(string? centralPath, string error) => new(ConfigSyncType.Failed, centralPath, [], [], null, error);

        // Nothing when there was nothing to tell, nor when this computer's file couldn't be read, which reading it tells
        public static List<ConfigSyncMessage> MessagesOf(ConfigSyncOutcome outcome)
        {
            ArgumentNullException.ThrowIfNull(outcome);
            var messages = new List<ConfigSyncMessage>();
            switch (outcome.Type)
            {
                case ConfigSyncType.Created:
                    messages.Add(new(MessageType.Info, $"Made the central configurations file {outcome.CentralPath} of this computer's configurations."));
                    break;
                case ConfigSyncType.Joined:
                    messages.Add(new(MessageType.Info, outcome.OwnCopyPath == null
                        ? $"This computer now uses the configurations of the central configurations file {outcome.CentralPath}, the same as its own."
                        : $"This computer now uses the configurations of the central configurations file {outcome.CentralPath}. Its own are kept in {outcome.OwnCopyPath}, from which \"Copy from a file…\" on the web's Settings page brings any back."));
                    break;
                case ConfigSyncType.Unreachable:
                    messages.Add(new(MessageType.Warning, $"{outcome.Error} This computer's configurations are used."));
                    break;
                case ConfigSyncType.Failed when outcome.CentralPath != null:
                    messages.Add(new(MessageType.Warning, $"{outcome.Error} So the configurations weren't synced, and this computer's are used."));
                    break;
            }
            foreach (var kept in outcome.KeptBoth)
                messages.Add(new(MessageType.Warning, $"The {TypeNameOf(kept.Section)} configuration \"{kept.Name}\" was changed both on this computer and in the central configurations file: the central one is kept as \"{kept.Name}\", this computer's as \"{kept.NameOfThisComputers}\"."));
            foreach (var dropped in outcome.DeletesDropped)
                messages.Add(new(MessageType.Warning, dropped.Section == nameof(AppConfig.Variables)
                    ? $"The variable \"{dropped.Name}\" was deleted, but it's kept, as {ConfigService.UsedBy(dropped.UsedBy)}."
                    : $"The {TypeNameOf(dropped.Section)} configuration \"{dropped.Name}\" was deleted, but it's kept, as {ConfigService.UsedBy(dropped.UsedBy)}."));
            foreach (var name in outcome.VariablesWithoutValue)
                messages.Add(new(MessageType.Warning, $"The variable \"{name}\" came from the central configurations file without a value: set this computer's value on the Settings page's Variables tab."));
            foreach (var replaced in outcome.FolderSettingsReplaced)
                messages.Add(new(MessageType.Warning, $"The {AppConfig.DisplayNameOf(replaced.Setting)} is now {Shown(replaced.Value)}, as in the central configurations file, in place of this computer's {(replaced.ValueOfThisComputers.Length == 0 ? "empty one" : Shown(replaced.ValueOfThisComputers))}."));
            foreach (var replaced in outcome.RateSettingsReplaced)
                messages.Add(new(MessageType.Warning, $"{nameof(RateSettings)}.{replaced.Setting} is now {ShownRateSetting(replaced.Value)}, as in the central configurations file, in place of this computer's {ShownRateSetting(replaced.ValueOfThisComputers)}."));
            return messages;
        }

        // E.g. "Trash below 250, sharp from 330, very sharp from 380" for a limit set, any other as the file has it
        private static string ShownRateSetting(string value)
        {
            try
            {
                if (JToken.Parse(value) is JObject written && written.ToObject<SharpnessLimits>() is { } limits)
                {
                    var trash = limits.TrashBelow is { } trashBelow ? $"{SharpnessLimits.DisplayNameOf(nameof(SharpnessLimits.TrashBelow))} {trashBelow}" : "never Trash";
                    return $"{trash}, {SharpnessLimits.DisplayNameOf(nameof(SharpnessLimits.SharpFrom)).ToLowerInvariant()} {limits.SharpFrom}, {SharpnessLimits.DisplayNameOf(nameof(SharpnessLimits.VerySharpFrom)).ToLowerInvariant()} {limits.VerySharpFrom}";
                }
            }
            catch (JsonException)
            {
            }
            return value;
        }

        // An empty folder setting is the folder itself
        private static string Shown(string folderSetting) => folderSetting.Length == 0 ? "empty" : $"\"{folderSetting}\"";

        // e.g. "rename" for RenameConfigs
        private static string TypeNameOf(string section) => section[..^"Configs".Length].ToLowerInvariant();

        // For a run's heading with -verbose: whether it used the central configurations; null without a central file
        public static string? StateOf(ConfigSyncOutcome outcome)
        {
            ArgumentNullException.ThrowIfNull(outcome);
            var state = outcome.Type switch
            {
                ConfigSyncType.NotSet => null,
                ConfigSyncType.UpToDate => "up to date",
                ConfigSyncType.Synced => "synced",
                ConfigSyncType.Created => "made now",
                ConfigSyncType.Joined => "joined now",
                ConfigSyncType.Unreachable => "not reached",
                _ => "not synced"
            };
            if (state == null) return null;
            return outcome.CentralPath == null ? $"Central configurations: {state}" : $"Central configurations: {outcome.CentralPath}, {state}";
        }
    }
}
