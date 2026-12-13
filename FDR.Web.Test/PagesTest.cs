using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using AngleSharp.Html.Parser;
using AwesomeAssertions;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Razor.Hosting;
using NUnit.Framework;

namespace FDR.Web.Test
{
    public class PagesTest : WebTestBase
    {
        // As the web has them compiled, so a new page is tested too: "/Hash", and "/" for the home page
        public static IEnumerable<string> PageAddresses()
        {
            return typeof(WebApp).Assembly.GetCustomAttributes<RazorCompiledItemAttribute>()
                .Where(item => item.Kind == "mvc.1.0.razor-page")
                .Select(item => item.Identifier.Replace("/Pages", "").Replace(".cshtml", ""))
                .Select(address => address == "/Index" ? "/" : address)
                .Order(StringComparer.Ordinal);
        }

        // The pages named after a command
        public static IEnumerable<Operation> CommandsWithPages()
        {
            foreach (var address in PageAddresses())
                if (Enum.TryParse(address.TrimStart('/'), false, out Operation command)) yield return command;
        }

        // The command pages with predefined configurations
        public static IEnumerable<Operation> CommandsWithConfigurations() => CommandsWithPages().Where(command => typeof(ConfigPageModel).IsAssignableFrom(PageModelOf(command)));

        // As the web has it compiled
        public static Type PageModelOf(Operation command) => typeof(WebApp).Assembly.GetCustomAttributes<RazorCompiledItemAttribute>()
            .Single(item => item.Identifier == $"/Pages/{command}.cshtml").Type.GetProperty("Model")!.PropertyType;

        // The page with its made-up configuration (see WebTestBase), if it has configurations
        public static string AddressOf(Operation command) => CommandsWithConfigurations().Contains(command) ? $"/{command}?config={ConfigurationOf(command)}" : $"/{command}";

        public static string ConfigurationOf(Operation command) => "test-" + command.ToString().ToLowerInvariant();

        [TestCaseSource(nameof(PageAddresses))]
        public async Task APageAnswersWithoutAnError(string address)
        {
            var page = await OpenPage(address);

            page.QuerySelectorAll(".validation-summary-errors li").Select(item => item.TextContent).Should().BeEmpty();
        }

        // The version <Version> in Directory.Build.props gives the web, as the command line's title shows it, so a page tells
        // which build runs
        [TestCaseSource(nameof(PageAddresses))]
        public async Task APageShowsTheVersionInItsFooter(string address)
        {
            var page = await OpenPage(address);

            page.QuerySelector("footer")!.TextContent.Trim().Should().Be($"© 2023 - FDR, version {typeof(WebApp).Assembly.GetName().Version}");
        }

        // The title, and the command's description in the info icon's popover: its paragraphs, and its points as a list
        [TestCaseSource(nameof(CommandsWithPages))]
        public async Task ACommandPageShowsItsCommandsHelp(Operation command)
        {
            var page = await OpenPage("/" + command);

            var title = page.QuerySelector("h1.page-title")!;
            title.TextContent.Trim().Should().Be(command.ToString());
            var description = new HtmlParser().ParseDocument(title.QuerySelector(".page-help")!.GetAttribute("data-bs-content")!);
            description.Body!.QuerySelectorAll("p, ul > li").Select(element => (element.LocalName, element.TextContent)).Should().Equal(
                CommandHelp.DescriptionOf(command).Select(paragraph => CommandHelp.IsPoint(paragraph) ? ("li", paragraph.Substring(2)) : ("p", paragraph)));
        }
    }
}
