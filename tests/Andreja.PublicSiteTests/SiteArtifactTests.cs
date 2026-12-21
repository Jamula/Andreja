using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Andreja.PublicSite;

namespace Andreja.PublicSiteTests;

[TestClass]
public sealed class SiteArtifactTests
{
    private static readonly DateOnly ReviewDate = new(2026, 12, 6);
    private string root = "";
    private string scratch = "";
    private string source = "";
    private string config = "";
    private string output = "";

    [TestInitialize]
    public void Initialize()
    {
        root = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Join(root, "Andreja.slnx")))
        {
            root = Directory.GetParent(root)?.FullName ?? throw new InvalidOperationException("Repository not found.");
        }

        scratch = Path.Join(root, "artifacts", "public-site-tests", Guid.NewGuid().ToString("N"));
        source = Path.Join(scratch, "content");
        config = Path.Join(source, "local.config.json");
        output = Path.Join(scratch, "site");
        Directory.CreateDirectory(source);
        foreach (var file in Directory.GetFiles(Path.Join(root, "src", "Andreja.PublicSite", "Content")))
        {
            File.Copy(file, Path.Join(source, Path.GetFileName(file)));
        }

        MutateContent(json =>
        {
            foreach (var page in json["pages"]!.AsArray())
            {
                page!["reviewed"] = "2026-12-06";
                page["expires"] = "2027-03-06";
            }
        });
        MutateGate(json =>
        {
            foreach (var gate in json["gates"]!.AsArray())
            {
                gate!["reviewed"] = "2026-12-06";
                gate["expires"] = "2027-03-06";
            }
        });
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(scratch, true);

    [TestMethod]
    public void BuildsUsefulVersionedLocalArtifactReproducibly()
    {
        Build();
        var second = Path.Join(scratch, "second");
        SiteArtifact.Build(source, config, second, root, ReviewDate);
        foreach (var file in Directory.GetFiles(output, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(output, file);
            CollectionAssert.AreEqual(File.ReadAllBytes(file), File.ReadAllBytes(Path.Join(second, relative)), relative);
        }

        var html = File.ReadAllText(Path.Join(output, "identity.html"));
        StringAssert.Contains(html, "Sign in with a passkey");
        StringAssert.Contains(html, "local-v2");
        StringAssert.Contains(html, "Revalidate before: 2027-03-06");
        StringAssert.Contains(html, "aria-live=\"polite\"");
        StringAssert.Contains(html, "noindex, nofollow, noarchive");
        var search = File.ReadAllText(Path.Join(output, "search-index.js"));
        StringAssert.Contains(search, "recovery");
        StringAssert.Contains(search, "developer-local-v2.html");
        var securityTxt = File.ReadAllText(Path.Join(output, ".well-known", "security.txt"));
        StringAssert.Contains(securityTxt, "UNPUBLISHED LOCAL REVIEW FIXTURE");
        StringAssert.Contains(securityTxt, "https://github.com/Jamula/Andreja/security/advisories/new");
        var headers = File.ReadAllText(Path.Join(output, "headers.json"));
        StringAssert.Contains(headers, "Content-Security-Policy");
        StringAssert.Contains(headers, "connect-src");
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Join(output, "manifest.json")))!;
        Assert.AreEqual("local-private-review-v1", manifest["securityTxt"]!.GetValue<string>());
        StringAssert.Contains(File.ReadAllText(Path.Join(output, "sbom.spdx.json")), "\"spdxVersion\": \"SPDX-2.3\"");
        var provenance = JsonNode.Parse(File.ReadAllText(Path.Join(output, "provenance.intoto.json")))!;
        var dependency = provenance["predicate"]!["buildDefinition"]!["resolvedDependencies"]![0]!;
        Assert.IsNotNull(dependency["digest"]!["sha256"]);
        Assert.IsNull(dependency["digest.sha256"]);
        Assert.AreEqual(
            JsonValueKind.Object,
            provenance["predicate"]!["runDetails"]!["builder"]!["version"]!.GetValueKind());
        var publicationGate = JsonNode.Parse(File.ReadAllText(Path.Join(output, "publication-gate.json")))!;
        Assert.AreEqual("BLOCKED", publicationGate["disposition"]!.GetValue<string>());
        Assert.HasCount(10, publicationGate["gates"]!.AsArray());
        Assert.IsNotNull(manifest["inputs"]!["docs/help/local-identity.md"]);
        Assert.IsNotNull(manifest["inputs"]!["SECURITY.md"]);
        Assert.IsNotNull(manifest["inputs"]!["supply-chain-policy.json"]);
        Assert.IsNotNull(manifest["inputs"]!["docs/legal/licensing-decision-packet.md"]);
        Assert.IsNotNull(manifest["inputs"]!["src/Andreja.PublicSite/SiteArtifact.cs"]);
        SiteArtifact.Verify(output, ReviewDate);
    }

    [TestMethod]
    [DataRow("mode", "public")]
    [DataRow("mode", "private-preview")]
    [DataRow("mode", "production")]
    [DataRow("headerProfile", "permissive")]
    [DataRow("baseUrl", "https://example.org/")]
    [DataRow("baseUrl", "http://localhost:4173/")]
    [DataRow("baseUrl", "http://127.0.0.1:80/")]
    [DataRow("baseUrl", "http://127.0.0.1:4173/app/")]
    [DataRow("baseUrl", "http://user:secret@127.0.0.1:4173/")]
    [DataRow("baseUrl", "http://127.0.0.1:4173/?publish=true")]
    [DataRow("baseUrl", "http://127.0.0.1:4173/#fragment")]
    public void RejectsUnsafeActualConfiguration(string field, string value)
    {
        var json = JsonNode.Parse(File.ReadAllText(config))!;
        json[field] = value;
        File.WriteAllText(config, json.ToJsonString());
        var error = Assert.ThrowsExactly<InvalidDataException>(Build);
        StringAssert.Contains(error.Message, field == "baseUrl" ? "baseUrl" : "mode/headerProfile");
        Assert.IsFalse(Directory.Exists(output), "Rejected input must not emit an artifact.");
    }

    [TestMethod]
    [DataRow("owner", "")]
    [DataRow("expires", "2026-12-06")]
    [DataRow("expires", "2027-10-15")]
    [DataRow("reviewed", "2026-12-07")]
    [DataRow("slug", "../Account/Login")]
    public void RejectsInvalidActualPageMetadata(string field, string value)
    {
        MutateContent(json => json["pages"]![0]![field] = value);
        var error = Assert.ThrowsExactly<InvalidDataException>(Build);
        StringAssert.Contains(error.Message, "Page");
    }

    [TestMethod]
    public void RejectsUnknownFieldsClaimsBrokenLinksAndMissingEvidence()
    {
        MutateContent(json => json["publishApproved"] = true);
        Assert.ThrowsExactly<JsonException>(Build);
        MutateContent(json => json.AsObject().Remove("publishApproved"));
        MutateContent(json => json["version"] = "production-v1");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(Build).Message, "version/locale");
        MutateContent(json =>
        {
            json["version"] = "local-v1";
            json["pages"]![0]!["claims"]!.AsArray().Add("CLM-001");
        });
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(Build).Message, "claims");
        MutateContent(json =>
        {
            json["pages"]![0]!["claims"]!.AsArray().Clear();
            json["pages"]![0]!["related"]!.AsArray().Add("missing");
        });
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(Build).Message, "broken related link missing");
        MutateContent(json =>
        {
            json["pages"]![0]!["related"]!.AsArray().RemoveAt(json["pages"]![0]!["related"]!.AsArray().Count - 1);
            json["pages"]![0]!["evidence"]![0] = "docs/missing.md";
        });
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(Build).Message, "missing evidence");
        MutateContent(json => json["pages"]![0]!["evidence"]![0] = "docs/../../.env");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(Build).Message, "Unapproved evidence path");
    }

    [TestMethod]
    public void RejectsPublicationGateThatClaimsApprovalOrLosesRequiredEvidence()
    {
        MutateGate(json => json["gates"]![0]!["status"] = "APPROVED");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(Build).Message, "Publication gate");
        MutateGate(json => json["gates"]![0]!["status"] = "BLOCKED-HUMAN-DECISION");
        MutateGate(json => json["gates"]![0]!["evidence"]!.AsArray().Clear());
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(Build).Message, "invalid blocked decision metadata");
    }

    [TestMethod]
    [DataRow("fetch('https://example.org')")]
    [DataRow("localStorage.setItem('query', 'text')")]
    [DataRow("document.cookie = 'test'")]
    [DataRow("results.innerHTML = input.value")]
    public void RejectsActualAssetBoundaryMutations(string mutation)
    {
        File.AppendAllText(Path.Join(source, "search.js"), mutation);
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(Build).Message, "search.js");
    }

    [TestMethod]
    public void EncodesUntrustedTextRatherThanAddingExecutableMarkup()
    {
        MutateContent(json => json["pages"]![0]!["sections"]![0]!["paragraphs"]![0] = "<script src=\"https://example.org\"></script>");
        Build();
        var html = File.ReadAllText(Path.Join(output, "index.html"));
        StringAssert.Contains(html, "&lt;script");
        Assert.IsFalse(html.Contains("<script src=\"https:", StringComparison.Ordinal));
    }

    [TestMethod]
    public void RejectsTamperingExtraRoutesStaleVersionsAndRehashedBrokenSearch()
    {
        Build();
        var file = Path.Join(output, "identity.html");
        var original = File.ReadAllText(file);
        File.AppendAllText(file, "<a href=\"/Account/Login\">Sign in</a>");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => SiteArtifact.Verify(output, ReviewDate)).Message, "identity.html");
        File.WriteAllText(file, original);
        File.WriteAllText(Path.Join(output, "account.html"), "unexpected");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => SiteArtifact.Verify(output, ReviewDate)).Message, "inventory");
        File.Delete(Path.Join(output, "account.html"));
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => SiteArtifact.Verify(output, new DateOnly(2027, 3, 6))).Message, "expired");

        var indexPath = Path.Join(output, "search-index.js");
        File.WriteAllText(indexPath, "window.siteIndex = [];\n");
        Rehash("search-index.js");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => SiteArtifact.Verify(output, ReviewDate)).Message, "Search index");
    }

    [TestMethod]
    public void RejectsRehashedLinkHeaderAndVersionMutations()
    {
        Build();
        var page = Path.Join(output, "index.html");
        File.WriteAllText(page, File.ReadAllText(page).Replace("identity.html", "missing.html", StringComparison.Ordinal));
        Rehash("index.html");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => SiteArtifact.Verify(output, ReviewDate)).Message, "Generated page");
        Directory.Delete(output, true);
        Build();
        File.WriteAllText(Path.Join(output, "headers.json"), "{}");
        Rehash("headers.json");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => SiteArtifact.Verify(output, ReviewDate)).Message, "headers.json");
        Directory.Delete(output, true);
        Build();
        var manifestPath = Path.Join(output, "manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!;
        manifest["version"] = "local-v3";
        File.WriteAllText(manifestPath, manifest.ToJsonString());
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => SiteArtifact.Verify(output, ReviewDate)).Message, "version/locale");
    }

    [TestMethod]
    public void RejectsRehashedPublicationSbomAndProvenanceMutations()
    {
        Build();
        var gatePath = Path.Join(output, "publication-gate.json");
        File.WriteAllText(gatePath, File.ReadAllText(gatePath).Replace(
            "BLOCKED-HUMAN-DECISION", "APPROVED-HUMAN-DECISION", StringComparison.Ordinal));
        Rehash("publication-gate.json");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => SiteArtifact.Verify(output, ReviewDate)).Message, "Publication gate");

        Directory.Delete(output, true);
        Build();
        var sbomPath = Path.Join(output, "sbom.spdx.json");
        File.AppendAllText(sbomPath, "\n");
        Rehash("sbom.spdx.json");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => SiteArtifact.Verify(output, ReviewDate)).Message, "SBOM");

        Directory.Delete(output, true);
        Build();
        var provenancePath = Path.Join(output, "provenance.intoto.json");
        File.AppendAllText(provenancePath, "\n");
        Rehash("provenance.intoto.json");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => SiteArtifact.Verify(output, ReviewDate)).Message, "Provenance");

        Directory.Delete(output, true);
        Build();
        var malformedProvenance = JsonNode.Parse(File.ReadAllText(Path.Join(output, "provenance.intoto.json")))!;
        var firstDependency = malformedProvenance["predicate"]!["buildDefinition"]!["resolvedDependencies"]![0]!;
        var dependencyHash = firstDependency["digest"]!["sha256"]!.GetValue<string>();
        firstDependency.AsObject().Remove("digest");
        firstDependency["digest.sha256"] = dependencyHash;
        malformedProvenance["predicate"]!["runDetails"]!["builder"]!["version"] = "v1";
        File.WriteAllText(Path.Join(output, "provenance.intoto.json"), malformedProvenance.ToJsonString());
        Rehash("provenance.intoto.json");
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidDataException>(() => SiteArtifact.Verify(output, ReviewDate)).Message,
            "Provenance schema");
    }

    [TestMethod]
    public void RejectsRehashedPublicationRobotsMutation()
    {
        Build();
        File.WriteAllText(Path.Join(output, "robots.txt"), "User-agent: *\nAllow: /\n");
        Rehash("robots.txt");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => SiteArtifact.Verify(output, ReviewDate)).Message, "robots.txt");
    }

    [TestMethod]
    public void NeverOverwritesExistingOutput()
    {
        Build();
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(Build).Message, "never deleted");
    }

    [TestMethod]
    public void GeneratorAndTestsRemainIndependentOfAppAndDataPlanes()
    {
        var generator = System.Xml.Linq.XDocument.Load(
            Path.Join(root, "src", "Andreja.PublicSite", "Andreja.PublicSite.csproj"));
        Assert.IsFalse(generator.Descendants("ProjectReference").Any(), "Static generator must not reference the application.");
        Assert.IsFalse(generator.Descendants("PackageReference").Any(), "Generator must remain framework-only.");
        var tests = System.Xml.Linq.XDocument.Load(
            Path.Join(root, "tests", "Andreja.PublicSiteTests", "Andreja.PublicSiteTests.csproj"));
        var references = tests.Descendants("ProjectReference").Select(reference => reference.Attribute("Include")!.Value).ToArray();
        Assert.HasCount(1, references);
        Assert.AreEqual(@"..\..\src\Andreja.PublicSite\Andreja.PublicSite.csproj", references[0]);
        Build();
        foreach (var html in Directory.GetFiles(output, "*.html"))
        {
            var text = File.ReadAllText(html);
            Assert.IsFalse(text.Contains("<form", StringComparison.OrdinalIgnoreCase), html);
            Assert.IsFalse(text.Contains("href=\"/Account", StringComparison.OrdinalIgnoreCase), html);
            Assert.IsFalse(text.Contains("src=\"http", StringComparison.OrdinalIgnoreCase), html);
            Assert.IsFalse(text.Contains("href=\"http", StringComparison.OrdinalIgnoreCase), html);
        }
    }

    [TestMethod]
    public void CommandLineCoversUsageVerificationAndRejectedBuild()
    {
        var asOf = DateOnly.FromDateTime(DateTime.UtcNow);
        var expires = asOf.AddDays(90);
        var asOfText = asOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var expiresText = expires.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        MutateContent(json =>
        {
            foreach (var page in json["pages"]!.AsArray())
            {
                page!["reviewed"] = asOfText;
                page["expires"] = expiresText;
            }
        });
        MutateGate(json =>
        {
            foreach (var gate in json["gates"]!.AsArray())
            {
                gate!["reviewed"] = asOfText;
                gate["expires"] = expiresText;
            }
        });

        var usage = RunCli();
        Assert.AreEqual(2, usage.ExitCode);
        StringAssert.Contains(usage.Error, "Usage:");

        var missing = RunCli("verify", Path.Join(scratch, "missing"));
        Assert.AreEqual(1, missing.ExitCode);
        StringAssert.Contains(missing.Error, "Site rejected:");

        var badDate = RunCli("build", source, config, Path.Join(scratch, "cli-bad"), "not-a-date");
        Assert.AreEqual(1, badDate.ExitCode);
        StringAssert.Contains(badDate.Error, "Site rejected:");

        var cliOutput = Path.Join(scratch, "cli-site");
        var built = RunCli("build", source, config, cliOutput, asOfText);
        Assert.AreEqual(0, built.ExitCode, built.Error);
        StringAssert.Contains(built.Output, "Unpublished local artifact built");

        var clockDated = RunCli("build", source, config, Path.Join(scratch, "cli-now"));
        Assert.AreEqual(0, clockDated.ExitCode, clockDated.Error);

        var verified = RunCli("verify", cliOutput);
        Assert.AreEqual(0, verified.ExitCode, verified.Error);
        StringAssert.Contains(verified.Output, "publication remains prohibited");

        var gate = RunCli("check-publication-gate", cliOutput);
        Assert.AreEqual(0, gate.ExitCode, gate.Error);
        StringAssert.Contains(gate.Output, "BLOCKED");
    }

    private (int ExitCode, string Output, string Error) RunCli(params string[] args)
    {
        var exeName = OperatingSystem.IsWindows()
            ? "Andreja.PublicSite.exe"
            : "Andreja.PublicSite";
        var exe = Path.Combine(AppContext.BaseDirectory, exeName);
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException("Public site CLI did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        Assert.IsTrue(process.WaitForExit(30_000), "Public site CLI timed out.");
        return (process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
    }

    private void Build() => SiteArtifact.Build(source, config, output, root, ReviewDate);

    private void MutateContent(Action<JsonNode> mutation)
    {
        var path = Path.Join(source, "site.json");
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        mutation(json);
        File.WriteAllText(path, json.ToJsonString());
    }

    private void MutateGate(Action<JsonNode> mutation)
    {
        var path = Path.Join(source, "publication-gate.json");
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        mutation(json);
        File.WriteAllText(path, json.ToJsonString());
    }

    private void Rehash(string name)
    {
        var path = Path.Join(output, "manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllText(path))!;
        manifest["files"]![name] = Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Join(output, name))));
        File.WriteAllText(path, manifest.ToJsonString());
    }
}
