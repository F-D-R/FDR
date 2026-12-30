using FDR.Tools.Library.Test;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    // NUnit runs a set-up only for the tests of its own namespace
    [SetUpFixture]
    public sealed class OnnxRuntimeForTheTests : OnnxRuntimeSetUp
    {
    }
}
