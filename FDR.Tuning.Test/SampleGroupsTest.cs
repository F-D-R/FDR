using System;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class SampleGroupsTest
    {
        private const string Folder = "<library>/240517_a";

        private static readonly DateTime Morning = new(2024, 5, 17, 6, 0, 0);

        private static LibraryPhoto Photo(string name, PhotoGroup? group, string? jpg = "a.jpg", string? error = null, DateTime? taken = null) =>
            new(name, jpg, taken ?? Morning, "One", null, 1200, 800, null, null, null, null, null, error) { Group = group };

        private static PhotoLibrary LibraryOf(params LibraryPhoto[] photos) => new([new LibraryFolder(Folder, photos)]);

        private static SamplePhoto Sample(string name, DateTime? taken = null) => new("id of " + name, null, name, Folder, "One", taken ?? Morning, default, name + ".jpg");

        private static Samples SamplesOf(params object[] lines) => lines.Aggregate(Samples.None, (samples, line) => samples.With(line));

        private static CategoryGiven Given(SamplePhoto sample, CategoryAnswer answer) => new(sample.Id, answer, default);

        [Test]
        public void TheKeywordsCountOverTheAnswerAndTheAnswerOverWhatItWasTakenFor()
        {
            var sample = Sample("1.CR3") with { Group = PhotoGroup.EverythingElse };
            var answered = SamplesOf(sample, Given(sample, CategoryAnswer.People));
            PhotoGroup? GroupIn(Samples samples, PhotoLibrary library, SamplePhoto? photo = null) => new SampleGroups(samples, library).Of(photo ?? sample);

            GroupIn(answered, LibraryOf(Photo("1.CR3", PhotoGroup.Animals))).Should().Be(PhotoGroup.Animals);
            GroupIn(answered, LibraryOf(Photo("1.CR3", null))).Should().Be(PhotoGroup.People, "without keywords the library doesn't tell");
            GroupIn(answered, LibraryOf(Photo("1.CR3", PhotoGroup.Animals, null, null, Morning.AddMinutes(1)))).Should().Be(PhotoGroup.People, "that's another photo under its name");
            GroupIn(answered, LibraryOf(Photo("1.CR3", PhotoGroup.Animals)), sample with { Taken = null }).Should().Be(PhotoGroup.Animals, "without a time the name has to do");
            GroupIn(answered, LibraryOf(Photo("1.CR3", PhotoGroup.Animals) with { Taken = null })).Should().Be(PhotoGroup.Animals);
            GroupIn(answered, PhotoLibrary.None).Should().Be(PhotoGroup.People);
            GroupIn(SamplesOf(sample), PhotoLibrary.None).Should().Be(PhotoGroup.EverythingElse);
            GroupIn(SamplesOf(sample), PhotoLibrary.None, sample with { Group = null }).Should().BeNull();
        }

        [Test]
        public void OnlyPhotosWithAGroupARawAndAJpgThatArentSamplesAreOffered()
        {
            var sample = Sample("sample.CR3");
            var takenOut = Sample("taken out.CR3");
            var skipped = Sample("skipped.CR3") with { Copy = null };
            var samples = SamplesOf(sample, takenOut, Given(takenOut, CategoryAnswer.Skip), skipped, Given(skipped, CategoryAnswer.Skip));
            var library = LibraryOf(Photo("1.CR3", PhotoGroup.Animals), Photo("2.CR3", PhotoGroup.EverythingElse), Photo("without keywords.CR3", null), Photo("a RAW alone.CR3", PhotoGroup.Animals, null), Photo("damaged.CR3", PhotoGroup.Animals, "a.jpg", "It's damaged."),
                Photo("sample.CR3", PhotoGroup.Animals), Photo("taken out.CR3", PhotoGroup.Animals), Photo("skipped.CR3", PhotoGroup.Animals));

            new SampleGroups(samples, library).FindMore().Select(photo => photo.FileName).Should().BeEquivalentTo("1.CR3", "2.CR3");
        }

        // Not even after more keywords are given
        [Test]
        public void TheOnesNotToLearnFromArentShownOrOffered()
        {
            SamplePhoto Animal(string name, double minutes) => Sample(name, Morning.AddMinutes(minutes)) with { Group = PhotoGroup.Animals };
            var chosen = Animal("chosen.CR3", 0);
            var samples = SamplesOf(chosen, new CheckingPhoto(chosen.Id, default), Animal("close.CR3", 4), Animal("later.CR3", 6));
            var groups = new SampleGroups(samples, LibraryOf(Photo("1.CR3", PhotoGroup.Animals, "a.jpg", null, Morning.AddMinutes(-4)), Photo("2.CR3", PhotoGroup.Animals, "a.jpg", null, Morning.AddMinutes(-6))));

            new SampleChoice(PhotoGroup.Animals, null, null).Of(samples, groups).Select(sample => sample.Name).Should().Equal("later.CR3");
            groups.FindMore().Select(photo => photo.FileName).Should().Equal("2.CR3");
        }

        [Test]
        public void TheOnesTakenLastComeFirstThenTheNewestDays()
        {
            var today = new DateTime(2026, 12, 29);
            SamplePhoto Animal(string name, DateTime? taken, DateTime added) => (Sample(name) with { Taken = taken, Added = added, Group = PhotoGroup.Animals });
            var samples = SamplesOf(Animal("a.CR3", Morning, default), Animal("b.CR3", Morning.AddDays(1).AddHours(1), default), Animal("c.CR3", Morning.AddDays(1), default), Animal("d.CR3", null, default) with { Folder = "<library>/other" }, Animal("e.CR3", Morning, today));

            new SampleChoice(PhotoGroup.Animals, null, null).Of(samples, new SampleGroups(samples, PhotoLibrary.None)).Select(sample => sample.Name).Should().Equal("e.CR3", "c.CR3", "b.CR3", "a.CR3", "d.CR3");
        }

        [Test]
        public void TheOnesTakenOutAreOnlyThoseWithTheirCopy()
        {
            var one = Sample("1.CR3");
            var other = Sample("2.CR3") with { Copy = null };
            var third = Sample("3.CR3");

            SampleChoice.TakenOutOf(SamplesOf(one, other, third, Given(one, CategoryAnswer.Skip), Given(other, CategoryAnswer.Skip))).Should().Equal(one);
        }
    }
}
