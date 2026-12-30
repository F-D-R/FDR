using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class PageLinksTest
    {
        [TestCase(0, 1)]
        [TestCase(60, 1)]
        [TestCase(61, 2)]
        [TestCase(120, 2)]
        [TestCase(121, 3)]
        public void AnotherPageStartsWhenOneIsFull(int count, int pages) => PageLinks.PagesOf(count, 60).Should().Be(pages);
    }
}
