using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class PictureAttributesTest : LibraryTestBase
    {
        private IReadOnlyList<PictureAttribute> AttributesOf(PhotoInfo info)
        {
            var name = $"240517_{database.Files().Count() + 1:000}";
            AddWith(name, info, $"{name}.jpg");
            return PictureAttributes.Read(LibraryPath, name)!;
        }

        [Test]
        [SetCulture("hu-HU")]
        public void AllThatTheCameraRecordedIsThereInItsOrder()
        {
            AttributesOf(new PhotoInfo()
            {
                Captured = TimeOf("10:11:12.34"), TimeZone = "+02:00", Camera = Camera, Lens = "RF100-500mm", FocalLength = 500, Aperture = 7.1, ShutterSpeed = 1 / 2000.0, Iso = 12800, ExposureCompensation = -2 / 3.0,
                FocusDistance = 12.34, Latitude = -47.1234567, Longitude = 19.5, Altitude = -12.3, Width = 8192, Height = 5464
            }).Select(attribute => $"{attribute.Name}: {attribute.Text}").Should().Equal(
                "Shooting time: 2024-05-17 10:11:12.34 +02:00", $"Camera: {Camera}", "Lens: RF100-500mm", "Focal length: 500 mm", "Aperture: f/7.1", "Shutter speed: 1/2000 s", "ISO: 12800", "Exposure compensation: -0.7 EV",
                "Focus distance: 12.34 m", "Picture size: 8192 × 5464 pixels", "GPS position: -47.12346, 19.5", "Altitude: -12.3 m");
        }

        [Test]
        public void WhatIsntKnownIsLeftOut()
        {
            AttributesOf(new PhotoInfo()).Should().BeEmpty();
            AttributesOf(new PhotoInfo() { TimeZone = "+02:00", Latitude = 47.5, Width = 8192 }).Should().BeEmpty();
            AttributesOf(new PhotoInfo() { Captured = TimeOf("10:11:12") }).Should().Equal(new PictureAttribute("Shooting time", "2024-05-17 10:11:12"));
        }

        [TestCase(0, "0 EV")]
        [TestCase(-0.04, "0 EV")]
        [TestCase(1 / 3.0, "+0.3 EV")]
        [TestCase(-2, "-2 EV")]
        public void AnExposureCompensationHasItsSign(double compensation, string expected)
        {
            AttributesOf(new PhotoInfo() { ExposureCompensation = compensation }).Should().Equal(new PictureAttribute("Exposure compensation", expected));
        }

        [Test]
        public void ThereAreNoneWithoutALibraryOrWithAnUnknownName()
        {
            AttributesOf(new PhotoInfo() { Camera = Camera });

            PictureAttributes.Read(LibraryPath, "240517_999").Should().BeNull();
            PictureAttributes.Read(Path.Combine(tempFolderPath, "place", "library.db"), "240517_001").Should().BeNull();
        }
    }
}
