using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // Which of a computer's graphics cards the AI model runs on, from what ONNX Runtime tells of them on Windows and on Linux
    public class GraphicsCardsTest
    {
        private static readonly GraphicsCard BuiltIn = new("Built-in", false, 0);
        private static readonly GraphicsCard Slower = new("Slower", true, 2);
        private static readonly GraphicsCard Faster = new("Faster", true, 1);

        [Test]
        public void TheFastestSeparateCardIsUsedNeverTheBuiltInOne()
        {
            GraphicsCard.BestOf([BuiltIn, Slower, Faster]).Should().Be(Faster);
            GraphicsCard.BestOf([Slower, BuiltIn]).Should().Be(Slower);
            GraphicsCard.BestOf([BuiltIn]).Should().BeNull();
            GraphicsCard.BestOf([]).Should().BeNull();
        }

        [Test]
        public void OnWindowsACardHasItsNameItsTypeAndItsPlace()
        {
            var separate = new Dictionary<string, string> { ["Description"] = "Test Card 2000", ["LUID"] = "99681", ["DxgiAdapterNumber"] = "1", ["DxgiHighPerformanceIndex"] = "0", ["Discrete"] = "1" };
            var builtIn = new Dictionary<string, string> { ["Description"] = "Test Graphics", ["LUID"] = "98138", ["DxgiAdapterNumber"] = "0", ["DxgiHighPerformanceIndex"] = "1", ["Discrete"] = "0" };

            GraphicsCard.From("Maker", separate).Should().Be(new GraphicsCard("Test Card 2000", true, 0));
            GraphicsCard.From("Maker", builtIn).Should().Be(new GraphicsCard("Test Graphics", false, 1));
        }

        // Without a name, and whether it's separate told of some makers' only; one not told isn't taken for one
        [Test]
        public void OnLinuxACardHasItsPlaceAndPerhapsItsType()
        {
            GraphicsCard.From("Maker", new Dictionary<string, string> { ["card_idx"] = "1", ["Discrete"] = "1", ["pci_bus_id"] = "0000:01:00.0" }).Should().Be(new GraphicsCard("Maker", true, 1));
            GraphicsCard.From("", new Dictionary<string, string> { ["card_idx"] = "0" }).Should().Be(new GraphicsCard("", false, 0));
            GraphicsCard.From(null, new Dictionary<string, string>()).Should().Be(new GraphicsCard("", false, int.MaxValue));
        }

        [Test]
        public void ACardIsNamedInTheMessagesIfItHasAName()
        {
            Faster.ToString().Should().Be("the graphics card (Faster)");
            new GraphicsCard("", true, 0).ToString().Should().Be("the graphics card");
        }

        // Whichever this computer has, none too, asked of the tests' own ONNX Runtime, without its add-on
        [Test]
        public void ThisComputersCardsAreFoundWithoutTheAddOn()
        {
            GraphicsCards.OfThisComputer.Find().Select(card => card.Place).Should().OnlyHaveUniqueItems();
        }
    }
}
