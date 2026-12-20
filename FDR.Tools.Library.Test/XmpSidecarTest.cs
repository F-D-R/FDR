using System;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using NUnit.Framework;
using XmpCore;
using static FDR.Tools.Library.XmpSidecar;

namespace FDR.Tools.Library.Test
{
    // How a RAW's XMP sidecar gets its rating: a new one, one with other programs' fields, Rate's own ratings, the ones set by hand
    // or by another program, putting back what was there, and sidecars that can't be read or written
    [TestFixture]
    public class XmpSidecarTest : TempFolderTestBase
    {
        private string path = null!;

        public override void SetUp()
        {
            base.SetUp();
            var folderPath = Path.Combine(tempFolderPath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folderPath);
            path = Path.Combine(folderPath, "260823_0101.xmp");
        }

        // As Lightroom writes one, with its develop settings and a keyword, unrated unless a rating is given
        private static string LightroomSidecar(string? rating = null) => $"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/" x:xmptk="Adobe XMP Core 7.0-c000 1.000000, 0000/00/00-00:00:00        ">
             <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
              <rdf:Description rdf:about=""
                xmlns:xmp="http://ns.adobe.com/xap/1.0/"
                xmlns:crs="http://ns.adobe.com/camera-raw-settings/1.0/"
                xmlns:dc="http://purl.org/dc/elements/1.1/"
                xmlns:other="http://example.com/a-program-nobody-knows/"
               {(rating != null ? $"xmp:Rating=\"{rating}\"" : "")}
               crs:Exposure2012="+0.35"
               other:Mood="calm">
               <dc:subject><rdf:Bag><rdf:li>bird</rdf:li></rdf:Bag></dc:subject>
              </rdf:Description>
             </rdf:RDF>
            </x:xmpmeta>
            """;

        private void WriteSidecar(string text, DateTime? lastChange = null)
        {
            File.WriteAllText(path, text);
            if (lastChange != null) File.SetLastWriteTimeUtc(path, lastChange.Value);
        }

        private IXmpMeta Read() => XmpMetaFactory.ParseFromBuffer(File.ReadAllBytes(path));

        private string? RatingThere() => Read().GetPropertyString(XmpConstants.NsXmp, "Rating");

        private static readonly DateTime Old = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        // The other programs' fields are still there, also of a program XmpCore doesn't know
        private void OthersAreKept()
        {
            var xmp = Read();
            xmp.GetPropertyString("http://ns.adobe.com/camera-raw-settings/1.0/", "Exposure2012").Should().Be("+0.35");
            xmp.GetPropertyString("http://example.com/a-program-nobody-knows/", "Mood").Should().Be("calm");
            xmp.GetArrayItem(XmpConstants.NsDC, "subject", 1).Value.Should().Be("bird");
        }

        private void NoTemporaryFileIsLeft() => Directory.GetFiles(Path.GetDirectoryName(path)!).Select(Path.GetFileName).Should().NotContain(name => name!.EndsWith(".tmp", StringComparison.Ordinal));

        // Just the rating, as Adobe's programs write a sidecar: UTF-8 without a byte order mark, no packet wrapper, the rating as an
        // attribute; noted as Rate's, made by it, with nothing there before
        [Test]
        public void ANewSidecarHoldsJustTheRating()
        {
            Update(path, false, 2, null, false).Should().Be(new Result(Outcome.Written, new Note(2, null, true), null, true));

            var bytes = File.ReadAllBytes(path);
            bytes.Take(3).Should().NotEqual(new byte[] { 0xEF, 0xBB, 0xBF });
            var text = Encoding.UTF8.GetString(bytes);
            text.Should().StartWith("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"").And.Contain("xmp:Rating=\"2\"").And.NotContain("<?xpacket");
            Read().Properties.Where(property => !string.IsNullOrEmpty(property.Path)).Select(property => (property.Path, property.Value)).Should().Equal(("xmp:Rating", "2"));
            NoTemporaryFileIsLeft();
        }

        // Into an unrated one, with no rating or 0, as Lightroom writes for none, everything else kept; what was there noted
        [TestCase(null)]
        [TestCase("0")]
        public void AnUnratedSidecarGetsTheRatingWithEverythingElseKept(string? before)
        {
            WriteSidecar(LightroomSidecar(before));

            Update(path, true, -1, null, false).Should().Be(new Result(Outcome.Written, new Note(-1, before, false), before));

            RatingThere().Should().Be("-1");
            OthersAreKept();
            NoTemporaryFileIsLeft();
        }

        // Set by hand or by another program, kept as it is, so the sidecar keeps its date; replaced when asked, what was there noted
        [TestCase("4")]
        [TestCase("-1")]
        [TestCase("2.5")]
        [TestCase("high")]
        public void ARatingSetIsKeptUnlessReplaced(string set)
        {
            WriteSidecar(LightroomSidecar(set), Old);

            Update(path, true, 2, null, false).Should().Be(new Result(Outcome.KeptAsSetByHand, null, set));

            File.GetLastWriteTimeUtc(path).Should().Be(Old);
            RatingThere().Should().Be(set);

            Update(path, true, 2, null, true).Should().Be(new Result(Outcome.Replaced, new Note(2, set, false), set));

            RatingThere().Should().Be("2");
            OthersAreKept();
        }

        // Already the rating to write: left as it is, the sidecar keeping its date; Rate's own when replacing, as it would be
        [TestCase(false)]
        [TestCase(true)]
        public void TheSameRatingSetIsUnchanged(bool replace)
        {
            WriteSidecar(LightroomSidecar("2"), Old);

            Update(path, true, 2, null, replace).Should().Be(new Result(Outcome.Unchanged, replace ? new Note(2, "2", false) : null, "2"));

            File.GetLastWriteTimeUtc(path).Should().Be(Old);
        }

        // Rate's own, as its note says, is updated whatever the setting, what was there before still noted; unchanged it isn't
        // written, so the sidecar keeps its date
        [TestCase(false)]
        [TestCase(true)]
        public void RatesOwnRatingIsUpdated(bool replace)
        {
            WriteSidecar(LightroomSidecar("2"), Old);
            var note = new Note(2, "4", false);

            Update(path, true, 2, note, replace).Should().Be(new Result(Outcome.Unchanged, note, "2"));
            File.GetLastWriteTimeUtc(path).Should().Be(Old);

            Update(path, true, 3, note, replace).Should().Be(new Result(Outcome.Written, new Note(3, "4", false), "2"));

            RatingThere().Should().Be("3");
            OthersAreKept();
        }

        // Rate's changed since, by hand or by another program, to another rating, to none or with the sidecar deleted, is the
        // user's: kept, also when Rate's no longer applies, the note kept so the next run knows it too; replaced when asked
        [TestCase("4")]
        [TestCase("0")]
        [TestCase(null)]
        public void RatesRatingChangedSinceIsKeptUnlessReplaced(string? changed)
        {
            WriteSidecar(LightroomSidecar(changed), Old);
            var note = new Note(2, null, true);

            Update(path, true, 3, note, false).Should().Be(new Result(Outcome.KeptAsSetByHand, note, changed));
            Update(path, true, null, note, false).Should().Be(new Result(null, note));

            File.GetLastWriteTimeUtc(path).Should().Be(Old);

            Update(path, true, 3, note, true).Should().Be(new Result(Outcome.Replaced, new Note(3, changed, false), changed));

            RatingThere().Should().Be("3");
        }

        [Test]
        public void RatesSidecarDeletedSinceIsntMadeAgainUnlessReplaced()
        {
            var note = new Note(2, null, true);

            Update(path, false, 3, note, false).Should().Be(new Result(Outcome.KeptAsSetByHand, note));
            File.Exists(path).Should().BeFalse();

            Update(path, false, 3, note, true).Should().Be(new Result(Outcome.Replaced, new Note(3, null, true), null, true));

            RatingThere().Should().Be("3");
        }

        // When Rate's no longer applies, the rating there before is put back, everything else kept, none taken off
        [TestCase("4")]
        [TestCase("0")]
        [TestCase(null)]
        public void WhatWasThereBeforeIsPutBack(string? before)
        {
            WriteSidecar(LightroomSidecar("2"));

            Update(path, true, null, new Note(2, before, false), false).Should().Be(new Result(Outcome.PutBack, null, "2"));

            RatingThere().Should().Be(before);
            OthersAreKept();
        }

        // A sidecar Rate made is deleted, unless another program has written into it since, which keeps it without the rating
        [Test]
        public void ASidecarMadeForTheRatingIsDeleted()
        {
            Update(path, false, 2, null, false);

            Update(path, true, null, new Note(2, null, true), false).Should().Be(new Result(Outcome.PutBack, null, "2", Deleted: true));

            File.Exists(path).Should().BeFalse();

            WriteSidecar(LightroomSidecar("2"));
            Update(path, true, null, new Note(2, null, true), false).Should().Be(new Result(Outcome.PutBack, null, "2"));

            RatingThere().Should().BeNull();
            OthersAreKept();
        }

        // One Rate didn't make stays, though nothing is left in it
        [Test]
        public void ASidecarNotMadeForTheRatingIsKeptEmpty()
        {
            WriteSidecar("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"></x:xmpmeta>");
            Update(path, true, 2, null, false);

            Update(path, true, null, new Note(2, null, false), false).Should().Be(new Result(Outcome.PutBack, null, "2"));

            Read().Properties.Should().BeEmpty();
        }

        // Nothing to write and nothing to put back: not even read
        [Test]
        public void NothingToDoLeavesItUnread()
        {
            WriteSidecar("not XMP at all");

            Update(path, true, null, null, true).Should().Be(new Result(null, null));
        }

        // Left as it is, its note kept, with why
        [TestCase("not XMP at all")]
        [TestCase("")]
        [TestCase("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF")]
        public void ASidecarThatCantBeReadIsLeftAlone(string text)
        {
            WriteSidecar(text, Old);
            var note = new Note(2, null, true);

            var result = Update(path, true, 3, note, true);

            (result.Outcome, result.Note).Should().Be((Outcome.CantRead, note));
            result.Failure.Should().NotBeNullOrEmpty();
            File.ReadAllText(path).Should().Be(text);
            File.GetLastWriteTimeUtc(path).Should().Be(Old);
        }

        // With why, the earlier note kept, as nothing changed; no temporary file left
        [Test]
        public void ASidecarThatCantBeWrittenKeepsItsNote()
        {
            Directory.CreateDirectory(path);
            var note = new Note(2, null, true);

            var result = Update(path, false, 3, note, true);

            (result.Outcome, result.Note).Should().Be((Outcome.CantWrite, note));
            result.Failure.Should().NotBeNullOrEmpty();
            NoTemporaryFileIsLeft();
        }

        // Rate's taken off one that can't be written is an error too, its note kept; tried for a while, as it may be busy
        [Test]
        public void ASidecarThatCantBePutBackKeepsItsNote()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Linux writes over a file that's open");
            WriteSidecar(LightroomSidecar("2"));
            var note = new Note(2, "4", false);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var result = Update(path, true, null, note, false);

                (result.Outcome, result.Note).Should().Be((Outcome.CantWrite, note));
            }
            RatingThere().Should().Be("2");
            NoTemporaryFileIsLeft();
        }

        // A sidecar Rate made that can't be deleted is an error too
        [Test]
        public void ASidecarThatCantBeDeletedKeepsItsNote()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Linux deletes a file that's open");
            Update(path, false, 2, null, false);
            var note = new Note(2, null, true);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var result = Update(path, true, null, note, false);

                (result.Outcome, result.Note).Should().Be((Outcome.CantWrite, note));
            }
            File.Exists(path).Should().BeTrue();
        }

        // 0 and none are unrated, as Lightroom writes 0 for it; any other was set
        [TestCase(null, false)]
        [TestCase("", false)]
        [TestCase(" ", false)]
        [TestCase("0", false)]
        [TestCase("0.0", false)]
        [TestCase("-1", true)]
        [TestCase("1", true)]
        [TestCase("5", true)]
        [TestCase("2.5", true)]
        [TestCase("high", true)]
        public void ARatingIsSetUnlessZeroOrNone(string? rating, bool set)
        {
            IsSet(rating).Should().Be(set);
        }

        // The RAW's name with .xmp in place of its extension, as Lightroom names it
        [TestCase("260823_0101.CR3", "260823_0101.xmp")]
        [TestCase("IMG_0001.cr2", "IMG_0001.xmp")]
        [TestCase("a.b.dng", "a.b.xmp")]
        public void ASidecarIsNamedAsItsRaw(string raw, string sidecar)
        {
            NameOf(raw).Should().Be(sidecar);
        }
    }
}
