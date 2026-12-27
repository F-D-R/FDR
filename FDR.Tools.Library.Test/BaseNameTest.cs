using System;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    public class BaseNameTest
    {
        [TestCase("240517_001.CR3", "240517_001")]
        [TestCase("240517_001.jpg", "240517_001")]
        [TestCase("240517_001c.jpg", "240517_001")]
        [TestCase("240517_001cm.jpg", "240517_001")]
        [TestCase("240517_001c2m.jpg", "240517_001")]
        [TestCase("240517_001_p10-6.jpg", "240517_001")]
        [TestCase("240517_001+.jpg", "240517_001")]
        [TestCase("240517_001-.jpg", "240517_001")]
        [TestCase("240517_001 (2).jpg", "240517_001")]
        [TestCase("20240517_0001s.jpg", "20240517_0001")]
        [TestCase("2024-05-17_1m.jpg", "2024-05-17_1")]
        [TestCase("Trip_240517_001c.jpg", "Trip_240517_001")]
        [TestCase("240517_1234567.jpg", "240517_1234567")]
        public void WhatIsAfterTheNumberIsLeftOut(string fileName, string baseName)
        {
            BaseName.Of(fileName).Should().Be(baseName);
        }

        [TestCase("240517_001-005p.jpg")]
        [TestCase("240517_001-231p2.jpg")]
        [TestCase("240517_129_134_135_136p.jpg")]
        public void APanoramaIsAPictureOfItsOwn(string fileName)
        {
            BaseName.Of(fileName).Should().Be(fileName[..^4]);
        }

        [TestCase("IMG_0001.CR2", "IMG_0001")]
        [TestCase("IMG_0001c.jpg", "IMG_0001")]
        [TestCase("DSC01234-m.jpg", "DSC01234")]
        [TestCase("_MG_0001_c.jpg", "_MG_0001")]
        public void ACamerasOwnNameIsTakenTheSame(string fileName, string baseName)
        {
            BaseName.Of(fileName).Should().Be(baseName);
        }

        [TestCase("01 Budapest.jpg")]
        [TestCase("Trip 2024 summer.jpg")]
        [TestCase("Trip2024 (2).jpg")]
        [TestCase("0001c.jpg")]
        [TestCase("IMG_001c.jpg")]
        [TestCase("2024-0517c.jpg")]
        [TestCase("IMG_0001c1.jpg")]
        [TestCase("Family.jpg")]
        public void AnyOtherNameIsKeptWhole(string fileName)
        {
            BaseName.Of(fileName).Should().Be(fileName[..^4]);
        }

        [TestCase("240517_001", "2024-05-17")]
        [TestCase("981003_201", "1998-10-03")]
        [TestCase("20240517_101112", "2024-05-17")]
        [TestCase("2024-05-17_1", "2024-05-17")]
        [TestCase("Trip_240517_001", "2024-05-17")]
        [TestCase("240517_001-005p", "2024-05-17")]
        [TestCase("241317_001", null)]
        [TestCase("240517", null)]
        [TestCase("IMG_0001", null)]
        [TestCase("Family", null)]
        public void TheDayIsTheOneInTheName(string baseName, string? day)
        {
            BaseName.DayOf(baseName).Should().Be(day == null ? null : DateOnly.Parse(day));
        }

        [Test]
        public void VerifysMarkerIsNoPartOfTheName()
        {
            BaseName.Of("240517_001c_invalid.jpg").Should().Be("240517_001");
            BaseName.Of("Family_invalid.jpg").Should().Be("Family");
        }
    }
}
