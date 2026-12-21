using Andreja.Docs;

namespace Andreja.DocsTests;

[TestClass]
public sealed class DocsProgramTests
{
    private readonly string repoRoot = RepositoryPaths.FindRoot();

    [TestMethod]
    public void CliRejectsMissingUsageAndUnknownCommands()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        Assert.AreEqual(2, Program.Execute([], stdout, stderr, repoRoot));
        StringAssert.Contains(stderr.ToString(), "Usage:");

        stdout.GetStringBuilder().Clear();
        stderr.GetStringBuilder().Clear();
        Assert.AreEqual(0, Program.Execute(["--help"], stdout, stderr, repoRoot));
        StringAssert.Contains(stdout.ToString(), "check-consistency");
        Assert.AreEqual(string.Empty, stderr.ToString());

        stdout.GetStringBuilder().Clear();
        Assert.AreEqual(0, Program.Execute(["-h"], stdout, stderr, repoRoot));

        stdout.GetStringBuilder().Clear();
        stderr.GetStringBuilder().Clear();
        Assert.AreEqual(2, Program.Execute(["nope"], stdout, stderr, repoRoot));
        StringAssert.Contains(stderr.ToString(), "Unknown subcommand: nope");

        stderr.GetStringBuilder().Clear();
        Assert.AreEqual(2, Program.Execute(["check-consistency", "--extra"], stdout, stderr, repoRoot));
        StringAssert.Contains(stderr.ToString(), "Unknown option for check-consistency");

        stderr.GetStringBuilder().Clear();
        Assert.AreEqual(
            2,
            Program.Execute(["check-feedback-readiness", "--extra"], stdout, stderr, repoRoot));
        StringAssert.Contains(stderr.ToString(), "Unknown option for check-feedback-readiness");

        stderr.GetStringBuilder().Clear();
        Assert.AreEqual(2, Program.Execute(["architecture-diagram", "--nope"], stdout, stderr, repoRoot));
        StringAssert.Contains(stderr.ToString(), "Unknown option for architecture-diagram");
    }

    [TestMethod]
    public void CliRejectsNullArguments()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => Program.Main(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => Program.Execute(null!, TextWriter.Null, TextWriter.Null));
        Assert.ThrowsExactly<ArgumentNullException>(() => Program.Execute([], null!, TextWriter.Null));
        Assert.ThrowsExactly<ArgumentNullException>(() => Program.Execute([], TextWriter.Null, null!));
    }

    [TestMethod]
    public void CliReportsIoFailuresWithoutStackDetail()
    {
        var blockingFile = Path.GetTempFileName();
        try
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            var exit = Program.Execute(["architecture-diagram"], stdout, stderr, blockingFile);

            Assert.AreEqual(1, exit);
            Assert.IsFalse(string.IsNullOrWhiteSpace(stderr.ToString()));
            StringAssert.DoesNotMatch(
                stderr.ToString(),
                new System.Text.RegularExpressions.Regex(@"\s+at\s+"));
        }
        finally
        {
            File.Delete(blockingFile);
        }
    }
}
