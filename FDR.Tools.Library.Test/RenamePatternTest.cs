using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;
using System.Text.RegularExpressions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class RenamePatternTest : TempFolderTestBase
    {
        private string folderPath = null!;
        private DirectoryInfo folder = null!;
        private string filePath = null!;
        private FileInfo file = null!;
        private ExifFile exifFile = null!;

        public override void SetUp()
        {
            base.SetUp();

            folderPath = Path.Combine(tempFolderPath, "temp", "testfolder");
            if (!Directory.Exists(folderPath))
                Directory.CreateDirectory(folderPath);

            filePath = Path.Combine(folderPath, "abcdef.txt");
            File.WriteAllText(filePath, "");
            File.SetCreationTime(filePath, new DateTime(2007, 8, 9));
            File.SetLastWriteTime(filePath, new DateTime(2010, 11, 12));
            file = new FileInfo(filePath);
            exifFile = new ExifFile(file);

            Directory.SetCreationTime(folderPath, new DateTime(2001, 2, 3));
            Directory.SetLastWriteTime(folderPath, new DateTime(2004, 5, 6));
            folder = new DirectoryInfo(folderPath);
        }

        [TestCase("{NAME}", "name")]
        [TestCase("abc{NAME}def", "name")]
        [TestCase("{NAME:0,2}", "name", "0,2")]
        [TestCase("abc{NAME:0,2}def", "name", "0,2")]
        [TestCase("{NAME:0,2:order}", "name", "0,2", "order")]
        [TestCase("abc{NAME:0,2:order}def", "name", "0,2", "order")]
        [TestCase("{EDATE:yyMMdd}", "edate", "yyMMdd")]
        [TestCase("{EDATE:yyMMdd_HHmmss}", "edate", "yyMMdd_HHmmss")]
        [TestCase("abc{EDATE:yyMMdd}def", "edate", "yyMMdd")]
        [TestCase("{COUNTER}", "counter")]
        [TestCase("{COUNTER:2}", "counter", "2")]
        [TestCase("abc{COUNTER:2}def", "counter", "2")]
        [TestCase("{COUNTER:2:edate}", "counter", "2", "EDATE")]
        [TestCase("abc{COUNTER:2:edate}def", "counter", "2", "EDATE")]
        public void RegexPatternTest(string pattern, string first, string? second = null, string? third = null)
        {
            Console.WriteLine("Regex: " + Rename.REGEX + " Pattern: " + pattern);

            var regex = new Regex(Rename.REGEX, RegexOptions.IgnoreCase | RegexOptions.Singleline);
            foreach (Match match in regex.Matches(pattern))
            {
                Console.WriteLine("First: " + first??"" + " First group: " + match.Groups[1].Value??"");
                string.Compare(match.Groups[1].Value, first, true).Should().Be(0, "'First group'");
                if (match.Groups.Count > 2 && !string.IsNullOrEmpty(match.Groups[2].Value))
                {
                    Console.WriteLine("Second: " + second??"" + " Second group: " + match.Groups[2].Value??"");
                    string.Compare(match.Groups[2].Value, second, true).Should().Be(0, "'Second group'");
                }
                if (match.Groups.Count > 3 && !string.IsNullOrEmpty(match.Groups[3].Value))
                {
                    Console.WriteLine("Third: " + third??"" + " Third group: " + match.Groups[3].Value??"");
                    string.Compare(match.Groups[3].Value, third, true).Should().Be(0, "'Third group'");
                }
            }
        }

        [Test]
        public void EvaluateNamePattern()
        {
            Rename.EvaluateNamePattern("pre_{name:0,2}_{name:2,2}_post", file)
                .Should().Be($"pre_ab_cd_post");
            Rename.EvaluateNamePattern("pre_{name:0,2}_{name:2,2}_post", folder)
                .Should().Be($"pre_te_st_post");

            Rename.EvaluateNamePattern("pre_{cdate:yyyy}_{cdate:MM}_{cdate:dd}_post", file)
                .Should().Be($"pre_2007_08_09_post");
            Rename.EvaluateNamePattern("pre_{cdate:yyyy_MM_dd}_post", file)
                .Should().Be($"pre_2007_08_09_post");
            Rename.EvaluateNamePattern("pre_{cdate:yyyy}_{cdate:MM}_{cdate:dd}_post", folder)
                .Should().Be($"pre_2001_02_03_post");
            Rename.EvaluateNamePattern("pre_{cdate:yyyy_MM_dd}_post", folder)
                .Should().Be($"pre_2001_02_03_post");

            Rename.EvaluateNamePattern("pre_{mdate:yyyy}_{mdate:MM}_{mdate:dd}_post", file)
                .Should().Be($"pre_2010_11_12_post");
            Rename.EvaluateNamePattern("pre_{mdate:yyyy_MM_dd}_post", file)
                .Should().Be($"pre_2010_11_12_post");
            Rename.EvaluateNamePattern("pre_{mdate:yyyy}_{mdate:MM}_{mdate:dd}_post", folder)
                .Should().Be($"pre_2004_05_06_post");
            Rename.EvaluateNamePattern("pre_{mdate:yyyy_MM_dd}_post", folder)
                .Should().Be($"pre_2004_05_06_post");

            var date = DateTime.Now;
            Rename.EvaluateNamePattern("pre_{now:yyyy}_{now:MM}_{now:dd}_post", null)
                .Should().Be($"pre_{date:yyyy}_{date:MM}_{date:dd}_post");
            Rename.EvaluateNamePattern("pre_{now:yyyy_MM_dd}_post", null)
                .Should().Be($"pre_{date:yyyy}_{date:MM}_{date:dd}_post");
        }

        [Test]
        public void EvaluateFileNamePattern()
        {
            Rename.EvaluateFileNamePattern("pre_{name:0,2}_{name:2,2}_post", file, 1)
                .Should().Be($"pre_ab_cd_post");

            Rename.EvaluateFileNamePattern("pre_{cdate:yyyy}_{cdate:MM}_{cdate:dd}_post", file, 1)
                .Should().Be($"pre_2007_08_09_post");
            Rename.EvaluateFileNamePattern("pre_{cdate:yyyy_MM_dd}_post", file, 1)
                .Should().Be($"pre_2007_08_09_post");

            Rename.EvaluateFileNamePattern("pre_{mdate:yyyy}_{mdate:MM}_{mdate:dd}_post", file, 1)
                .Should().Be($"pre_2010_11_12_post");
            Rename.EvaluateFileNamePattern("pre_{mdate:yyyy_MM_dd}_post", file, 1)
                .Should().Be($"pre_2010_11_12_post");

            var date = DateTime.Now;
            Rename.EvaluateFileNamePattern("pre_{now:yyyy}_{now:MM}_{now:dd}_post", (FileInfo?)null, 1)
                .Should().Be($"pre_{date:yyyy}_{date:MM}_{date:dd}_post");
            Rename.EvaluateFileNamePattern("pre_{now:yyyy_MM_dd}_post", (FileInfo?)null, 1)
                .Should().Be($"pre_{date:yyyy}_{date:MM}_{date:dd}_post");

            Rename.EvaluateFileNamePattern("pre_{pfolder:0,2}_{pfolder:2,2}_post", file, 1)
                .Should().Be($"pre_te_st_post");

            Rename.EvaluateFileNamePattern("pre_{counter}_{counter:3}_post", (FileInfo?)null, 1)
                .Should().Be($"pre_1_001_post");
        }

        [TestCase("{name:4,10}", "ef")]
        [TestCase("{name:0,6}", "abcdef")]
        [TestCase("{NAME:5,2}", "f")]
        [TestCase("{pfolder:4,100}", "folder")]
        public void APartRunningPastTheEndOfTheNameTakesWhatIsThere(string pattern, string part)
        {
            Rename.EvaluateFileNamePattern(pattern, file, 1).Should().Be(part);
        }

        [TestCase("{name:6,2}", "{name:6,2} starts at character 6, counted from 0, but \"abcdef\" has only 6 characters")]
        [TestCase("{NAME:9,1}", "{NAME:9,1} starts at character 9, counted from 0, but \"abcdef\" has only 6 characters")]
        [TestCase("{pfolder:10,1}", "{pfolder:10,1} starts at character 10, counted from 0, but \"testfolder\" has only 10 characters")]
        public void APartStartingAfterTheEndOfTheNameIsAnError(string pattern, string message)
        {
            // It would be empty, and could leave a file without a name
            var evaluate = () => Rename.EvaluateFileNamePattern(pattern, file, 1);
            evaluate.Should().Throw<ArgumentException>().Which.Message.Should().Be(message);
        }

        [TestCase("a*b?{name}", "\"a*b?abcdef\" can't be a file name, as it has \"*\" and \"?\"")]
        [TestCase("{name}|x", "\"abcdef|x\" can't be a file name, as it has \"|\"")]
        [TestCase("<{name}>\"", "\"<abcdef>\"\" can't be a file name, as it has \"<\", \">\" and \"\"\"")]
        [TestCase("ab:c/{name}", "\"ab:c\" can't be a folder name, as it has \":\"")]
        [TestCase("RAW\\x*y\\{name}", "\"x*y\" can't be a folder name, as it has \"*\"")]
        [TestCase("a\tb", "\"a\tb\" can't be a file name, as it has a control character")]
        public void ANameWithCharactersWindowsRefusesIsAnError(string pattern, string message)
        {
            // Windows refuses them in a file's or a folder's name, and so does the NAS's share reached from Windows
            var evaluate = () => Rename.EvaluateFileNamePattern(pattern, file, 1);
            evaluate.Should().Throw<ArgumentException>().Which.Message.Should().Be(message);
        }

        [Test]
        public void ADateWithATimeSeparatorIsAnError()
        {
            // The time zone's offset, e.g. +01:00
            var evaluate = () => Rename.EvaluateFileNamePattern("{mdate:yyMMdd_zzz}", file, 1);
            evaluate.Should().Throw<ArgumentException>().Which.Message.Should().EndWith(" can't be a file name, as it has \":\"");
        }

        [TestCase("{cdate:yyyy/MM/dd}", "/", "cdate")]
        [TestCase("{mdate:yyyy\\/MM}", "/", "mdate")]
        [TestCase("{mdate:yyyy'/'MM}", "/", "mdate")]
        [TestCase("{now:yyyy\\\\MM}", "\\", "now")]
        [TestCase("{edate:yyyy/MM}", "/", "edate")]
        [TestCase("{SDATE:yyyy/MM}", "/", "SDATE")]
        public void ADateCantMakeFolders(string pattern, string separator, string placeholder)
        {
            // Not even on purpose, as separate placeholders make the folders; a "/" in the format is the date separator of the
            // regional settings, which may be one or not
            var message = $"{pattern} has \"{separator}\", which a date can't have: for folders, put it between placeholders, e.g. {{{placeholder}:yyyy}}/{{{placeholder}:MM}}, and in the date use \"-\" or \"_\"";
            var evaluate = () => Rename.EvaluateFileNamePattern(pattern, file, 1);
            evaluate.Should().Throw<ArgumentException>().Which.Message.Should().Be(message);
            var evaluateExif = () => Rename.EvaluateFileNamePattern(pattern, exifFile, 1);
            evaluateExif.Should().Throw<ArgumentException>().Which.Message.Should().Be(message);
        }

        [TestCase("{edate:yyMMdd_HH:mm}")]
        [TestCase("{cdate:HH:mm}")]
        [TestCase("{now:yyyy:MM}")]
        public void ADateCantHaveATimeSeparator(string pattern)
        {
            // It ends the format, so the rest was left out without a word
            var evaluate = () => Rename.EvaluateFileNamePattern(pattern, file, 1);
            evaluate.Should().Throw<ArgumentException>().Which.Message.Should().Be($"{pattern} has \":\", which a file name can't have: use \"-\" or \"_\" instead");
        }

        [TestCase("{cdate:yyyy-MM-dd}", "2007-08-09")]
        [TestCase("{cdate:yyyy}/{cdate:MM}\\{mdate:dd}", "2007/08\\12")]
        [TestCase("{mdate:yyyy.MM.dd_HH-mm}", "2010.11.12_00-00")]
        public void ADateWithOtherSeparatorsAndFoldersBetweenDatesAreNotRefused(string pattern, string name)
        {
            Rename.EvaluateFileNamePattern(pattern, file, 1).Should().Be(name);
        }

        [TestCase("{cdate}", "070809")]
        [TestCase("{mdate}", "101112")]
        [TestCase("{CDATE}_{name}", "070809_abcdef")]
        [TestCase("{edate}", "070809")]
        [TestCase("{sdate}", "070809")]
        [TestCase("{mdate:}", "101112")]
        public void ADateWithoutAFormatIsInTheDateFoldersDefault(string pattern, string name)
        {
            // yyMMdd, not the date and the time of the regional settings, with a ":"
            Rename.EvaluateFileNamePattern(pattern, file, 1).Should().Be(name);
            Rename.EvaluateFileNamePattern(pattern, exifFile, 1).Should().Be(name);
        }

        [Test]
        public void TheCurrentDateWithoutAFormatIsInTheDateFoldersDefault()
        {
            Rename.EvaluateFileNamePattern("{now}", (FileInfo?)null, 1).Should().Be(DateTime.Now.ToString("yyMMdd"));
        }

        [TestCase("{now}")]
        [TestCase("{cdate}")]
        [TestCase("{mdate}")]
        [TestCase("{edate}")]
        [TestCase("{sdate}")]
        public void TheTextOfADateWithoutAFormatNamesTheDefault(string placeholder)
        {
            Rename.GetRenamePlaceholderList()[placeholder].Should().Contain("as yyMMdd");
        }

        [Test]
        public void EveryDateFormatterTheEditorOffersGivesADateANameCanHave()
        {
            // After a year, so a letter isn't taken as a standard format (e.g. "t", the short time); the escape character takes
            // a letter after it
            foreach (var formatter in Rename.GetDateFormatters().Keys.Where(formatter => formatter != "\\"))
            {
                var evaluate = () => Rename.EvaluateFileNamePattern($"{{now:yyyy{formatter}}}", (FileInfo?)null, 1);
                evaluate.Should().NotThrow(formatter);
            }
        }

        [Test]
        public void TheEditorOffersTheFractionsOfASecond()
        {
            Rename.GetDateFormatters().Keys.Should().Contain(["f", "ff", "fff"]);
        }

        [TestCase("RAW/{name}", "RAW/abcdef")]
        [TestCase("..\\{name}", "..\\abcdef")]
        [TestCase("../{name}", "../abcdef")]
        [TestCase("./{name}", "./abcdef")]
        [TestCase("{name:0,2}/{name:2,2}\\{name}", "ab/cd\\abcdef")]
        public void FoldersInFrontOfTheNameAreNotRefused(string pattern, string name)
        {
            Rename.EvaluateFileNamePattern(pattern, file, 1).Should().Be(name);
        }

        [TestCase("/Photos/{name}")]
        [TestCase("\\Photos\\{name}")]
        [TestCase("\\\\nas\\photo\\{name}")]
        [TestCase("//nas/photo/{name}")]
        public void APatternCantStartAtTheTopOfADrive(string pattern)
        {
            // The new place goes from the files' folder: on Windows "\Photos" would be on the drive the program was started from
            var evaluate = () => Rename.EvaluateFileNamePattern(pattern, file, 1);
            evaluate.Should().Throw<ArgumentException>().Which.Message.Should()
                .Be("A pattern can't start with \"/\" or \"\\\", the top of a drive or a network place: it goes from the files' own folder, e.g. RAW/{name}, or ../{name} for the folder above");
        }

        [TestCase("D:\\Photos\\{name}", "D:")]
        [TestCase("d:/{name}", "d:")]
        [TestCase("C:{name}", "C:")]
        [TestCase("a:b/{name}", "a:")]
        public void APatternCantStartWithADrive(string pattern, string drive)
        {
            var evaluate = () => Rename.EvaluateFileNamePattern(pattern, file, 1);
            evaluate.Should().Throw<ArgumentException>().Which.Message.Should()
                .Be($"A pattern can't start with a drive (\"{drive}\"): it goes from the files' own folder, e.g. RAW/{{name}}, or ../{{name}} for the folder above");
        }

        [TestCase("/Photos/{name}")]
        [TestCase("D:\\Photos\\{name}")]
        public void ARunsPatternCantStartAtADriveEither(string pattern)
        {
            // The run's path, with the separators turned into the system's
            var config = new RenameConfig() { FilenamePattern = pattern };
            var calculate = () => Rename.CalculateFileName(exifFile, config);
            calculate.Should().Throw<ArgumentException>().Which.Message.Should().StartWith("A pattern can't start with ");
        }

        [TestCase("{name:a,2}", "name")]
        [TestCase("{name:-1,2}", "name")]
        [TestCase("{name:0,0}", "name")]
        [TestCase("{pfolder:0,x}", "pfolder")]
        public void APartNeedsAStartFrom0AndALengthFrom1(string pattern, string placeholder)
        {
            var evaluate = () => Rename.EvaluateFileNamePattern(pattern, file, 1);
            evaluate.Should().Throw<ArgumentException>().Which.Message.Should()
                .Be($"{pattern} needs a start from 0 and a length from 1, e.g. {{{placeholder}:0,4}}");
        }

        [Test]
        public void EvaluateExifFileNamePattern()
        {
            Rename.EvaluateFileNamePattern("pre_{name:0,2}_{name:2,2}_post", exifFile, 1)
                .Should().Be($"pre_ab_cd_post");

            Rename.EvaluateFileNamePattern("pre_{cdate:yyyy}_{cdate:MM}_{cdate:dd}_post", exifFile, 1)
                .Should().Be($"pre_2007_08_09_post");
            Rename.EvaluateFileNamePattern("pre_{cdate:yyyy_MM_dd}_post", exifFile, 1)
                .Should().Be($"pre_2007_08_09_post");

            Rename.EvaluateFileNamePattern("pre_{mdate:yyyy}_{mdate:MM}_{mdate:dd}_post", exifFile, 1)
                .Should().Be($"pre_2010_11_12_post");
            Rename.EvaluateFileNamePattern("pre_{mdate:yyyy_MM_dd}_post", exifFile, 1)
                .Should().Be($"pre_2010_11_12_post");

            var date = DateTime.Now;
            Rename.EvaluateFileNamePattern("pre_{now:yyyy}_{now:MM}_{now:dd}_post", (ExifFile?)null, 1)
                .Should().Be($"pre_{date:yyyy}_{date:MM}_{date:dd}_post");
            Rename.EvaluateFileNamePattern("pre_{now:yyyy_MM_dd}_post", (ExifFile?)null, 1)
                .Should().Be($"pre_{date:yyyy}_{date:MM}_{date:dd}_post");

            Rename.EvaluateFileNamePattern("pre_{pfolder:0,2}_{pfolder:2,2}_post", exifFile, 1)
                .Should().Be($"pre_te_st_post");

            Rename.EvaluateFileNamePattern("pre_{counter}_{counter:3}_post", (ExifFile?)null, 1)
                .Should().Be($"pre_1_001_post");
        }

        [Test]
        public void EvaluateTheExifDateAndTheWholeFolderName()
        {
            // {edate} (or {sdate}) is the photo's EXIF date, not its file dates, and {pfolder} without a range the whole name of
            // the photo's folder. Both evaluators give the same; the one for a FileInfo makes the web's example.
            var photo = files.Add(folderPath, "photo.jpg", folderPath, "photo.jpg", new DateTime(2007, 8, 9), new DateTime(2010, 11, 12), new DateTime(2001, 2, 3, 4, 5, 6));
            files.CreateFiles();

            Rename.EvaluateFileNamePattern("{pfolder}_{edate:yyMMdd_HHmmss}_{sdate:yyyy}", photo, 1)
                .Should().Be("testfolder_010203_040506_2001");
            Rename.EvaluateFileNamePattern("{pfolder}_{edate:yyMMdd_HHmmss}_{sdate:yyyy}", new ExifFile(photo), 1)
                .Should().Be("testfolder_010203_040506_2001");
        }

        [TestCase('/', "a/b/{mdate:yyyy\\_MM}/c")]
        [TestCase('\\', "a\\b\\{mdate:yyyy\\_MM}\\c")]
        public void BothSeparatorsBetweenThePlaceholdersBecomeTheGivenOne(char separator, string result)
        {
            // Linux's "/" too, which a run on Windows doesn't give
            Rename.WithFolderSeparator("a\\b/{mdate:yyyy\\_MM}\\c", separator).Should().Be(result);
        }

        [TestCase("RAW/{name}", "RAW", "abcdef.txt")]
        [TestCase("RAW\\{name}", "RAW", "abcdef.txt")]
        [TestCase("a\\b/{name}", "a", "b", "abcdef.txt")]
        [TestCase("{mdate:yyyy}\\{mdate:yyyy\\_MM}", "2010", "2010_11.txt")]
        public void ThePatternsFoldersGetTheSeparatorOfTheSystem(string pattern, params string[] names)
        {
            // Both are folders, so a pattern written on Windows (e.g. in a shared configurations file) moves the files the same on
            // Linux, where a "\" would be a character of the name. Not a placeholder's "\", the escape character of a date format.
            var config = new RenameConfig() { FilenamePattern = pattern };
            Rename.CalculateFileName(exifFile, config).Should().Be(Path.Combine([folderPath, .. names]));
        }

        [Test]
        public void CalculateFileName()
        {
            var config = new RenameConfig();
            var date = DateTime.Now;

            config.FilenamePattern = "PRE_{name:0,2}_{name:2,2}_post";
            config.FilenameCase = CharacterCasing.unchanged;
            config.ExtensionCase = CharacterCasing.unchanged;
            Rename.CalculateFileName(exifFile, config)
                .Should().Be(Path.Combine(folderPath, "PRE_ab_cd_post.txt"));

            config.FilenamePattern = "PRE_{name:0,2}_{name:2,2}_post";
            config.FilenameCase = CharacterCasing.upper;
            config.ExtensionCase = CharacterCasing.lower;
            Rename.CalculateFileName(exifFile, config)
                .Should().Be(Path.Combine(folderPath, "PRE_AB_CD_POST.txt"));

            config.FilenamePattern = "PRE_{name:0,2}_{name:2,2}_post";
            config.FilenameCase = CharacterCasing.lower;
            config.ExtensionCase = CharacterCasing.upper;
            Rename.CalculateFileName(exifFile, config)
                .Should().Be(Path.Combine(folderPath, "pre_ab_cd_post.TXT"));


            config.FilenamePattern = "PRE_{cdate:yyyy}_{cdate:MM}_{cdate:dd}_post";
            config.FilenameCase = CharacterCasing.unchanged;
            config.ExtensionCase = CharacterCasing.unchanged;
            Rename.CalculateFileName(exifFile, config)
                .Should().Be(Path.Combine(folderPath, "PRE_2007_08_09_post.txt"));

            config.FilenamePattern = "PRE_{cdate:yyyy}_{cdate:MM}_{cdate:dd}_post";
            config.FilenameCase = CharacterCasing.upper;
            config.ExtensionCase = CharacterCasing.lower;
            Rename.CalculateFileName(exifFile, config)
                .Should().Be(Path.Combine(folderPath, "PRE_2007_08_09_POST.txt"));

            config.FilenamePattern = "PRE_{cdate:yyyy}_{cdate:MM}_{cdate:dd}_post";
            config.FilenameCase = CharacterCasing.lower;
            config.ExtensionCase = CharacterCasing.upper;
            Rename.CalculateFileName(exifFile, config)
                .Should().Be(Path.Combine(folderPath, "pre_2007_08_09_post.TXT"));


            config.FilenamePattern = "PRE_{mdate:yyyy}_{mdate:MM}_{mdate:dd}_post";
            config.FilenameCase = CharacterCasing.unchanged;
            config.ExtensionCase = CharacterCasing.unchanged;
            Rename.CalculateFileName(exifFile, config)
                .Should().Be(Path.Combine(folderPath, "PRE_2010_11_12_post.txt"));

            config.FilenamePattern = "PRE_{mdate:yyyy}_{mdate:MM}_{mdate:dd}_post";
            config.FilenameCase = CharacterCasing.upper;
            config.ExtensionCase = CharacterCasing.lower;
            Rename.CalculateFileName(exifFile, config)
                .Should().Be(Path.Combine(folderPath, "PRE_2010_11_12_POST.txt"));

            config.FilenamePattern = "PRE_{mdate:yyyy}_{mdate:MM}_{mdate:dd}_post";
            config.FilenameCase = CharacterCasing.lower;
            config.ExtensionCase = CharacterCasing.upper;
            Rename.CalculateFileName(exifFile, config)
                .Should().Be(Path.Combine(folderPath, "pre_2010_11_12_post.TXT"));


            config.FilenamePattern = "PRE_{now:yyyy}_{now:MM}_{now:dd}_post";
            config.FilenameCase = CharacterCasing.unchanged;
            config.ExtensionCase = CharacterCasing.unchanged;
            Rename.CalculateFileName(exifFile, config)
                .Should().Be(Path.Combine(folderPath, $"PRE_{date:yyyy}_{date:MM}_{date:dd}_post.txt"));

            config.FilenamePattern = "PRE_{now:yyyy}_{now:MM}_{now:dd}_post";
            config.FilenameCase = CharacterCasing.upper;
            config.ExtensionCase = CharacterCasing.lower;
            Rename.CalculateFileName(exifFile, config)
                .Should().Be(Path.Combine(folderPath, $"PRE_{date:yyyy}_{date:MM}_{date:dd}_POST.txt"));

            config.FilenamePattern = "PRE_{now:yyyy}_{now:MM}_{now:dd}_post";
            config.FilenameCase = CharacterCasing.lower;
            config.ExtensionCase = CharacterCasing.upper;
            Rename.CalculateFileName(exifFile, config)
                .Should().Be(Path.Combine(folderPath, $"pre_{date:yyyy}_{date:MM}_{date:dd}_post.TXT"));
        }

        [TestCase("abcdef.txt", true)]
        [TestCase("abcdef.txt", null, typeof(ArgumentNullException))]
        [TestCase(null, true, typeof(ArgumentNullException))]
        [TestCase("xxxxxxxxxxxx", true, typeof(FileNotFoundException))]
        public void CalculateFileNameValidationTests(string? fileName, bool? validConfig, Type? ex = null)
        {
            ExifFile? ef = null;
            if (!string.IsNullOrWhiteSpace(fileName))
                ef = new ExifFile(new FileInfo(Path.Combine(folderPath, fileName)));

            RenameConfig? config = new RenameConfig();
            if (validConfig == null)
                config = null;

            if (ex != null)
                Assert.Throws(ex, delegate { Rename.CalculateFileName(ef!, config!); });
            else
                Assert.That(Rename.CalculateFileName(ef!, config!), Is.Not.Null);
        }

    }
}