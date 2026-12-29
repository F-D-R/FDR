using System;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class PhotoGroupTest
    {
        [TestCase(PhotoGroup.Animals, "bird, animal")]
        [TestCase(PhotoGroup.Animals, "Animal")]
        [TestCase(PhotoGroup.Animals, "sea", "tenger,  ANIMAL ,hal")]
        [TestCase(PhotoGroup.Animals, "people\nanimal")]
        [TestCase(PhotoGroup.People, "child, people")]
        [TestCase(PhotoGroup.EverythingElse, "landscape")]
        [TestCase(PhotoGroup.EverythingElse, "animals, wild animal, peoples")]
        [TestCase(null, " , ")]
        [TestCase(null)]
        public void TheKeywordsTellTheGroup(PhotoGroup? group, params string[] lists)
        {
            new GroupKeywords("animal", "people").GroupOf(lists).Should().Be(group);
        }

        [Test]
        public void EachAnswerHasItsGroup()
        {
            Enum.GetValues<CategoryAnswer>().GroupBy(PhotoGroups.Of).ToDictionary(group => group.Key?.ToString() ?? "none", group => group.ToArray()).Should().BeEquivalentTo(new System.Collections.Generic.Dictionary<string, CategoryAnswer[]>()
            {
                ["Animals"] = [CategoryAnswer.Bird, CategoryAnswer.Mammal, CategoryAnswer.OtherAnimal],
                ["People"] = [CategoryAnswer.People],
                ["EverythingElse"] = [CategoryAnswer.Landscape, CategoryAnswer.Buildings, CategoryAnswer.Vehicles, CategoryAnswer.Plants, CategoryAnswer.SomethingElse],
                ["none"] = [CategoryAnswer.Skip]
            });
        }

        [TestCase("animal", "people", null)]
        [TestCase("wild animal", "people", null)]
        [TestCase("", "people", "Give a keyword for both.")]
        [TestCase("animal", "", "Give a keyword for both.")]
        [TestCase("animal, bird", "people", "Give one keyword for each, without a comma.")]
        [TestCase("animal", "man\nwoman", "Give one keyword for each, without a comma.")]
        [TestCase("People", "people", "Give two different keywords.")]
        public void KeywordsThatCantBeUsedAreAnError(string animals, string people, string? error)
        {
            new GroupKeywords(animals, people).Error.Should().Be(error);
        }
    }
}
