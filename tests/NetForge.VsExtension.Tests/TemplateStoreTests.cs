using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Mail;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NetForge.VsExtension.Core;
using Xunit;

namespace NetForge.VsExtension.Tests
{
    /// <summary>
    /// Runs the real <c>dotnet new</c> against a template store of its own. Only a second project, and a store that an
    /// older version left behind, show whether the extension keeps exactly one copy of the template.
    /// </summary>
    public sealed class TemplateStoreTests : IDisposable
    {
        private readonly string _work = Path.Combine(Path.GetTempPath(), "nfvs-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        private readonly string _home = Environment.GetEnvironmentVariable("DOTNET_CLI_HOME");
        private static readonly string Bundled = DotNetCli.FindBundledTemplate();

        public TemplateStoreTests()
        {
            Directory.CreateDirectory(_work);
            Environment.SetEnvironmentVariable("DOTNET_CLI_HOME", Path.Combine(_work, "home"));
            // Or .NET adds each new home to the user's PATH in Windows, for good.
            Environment.SetEnvironmentVariable("DOTNET_ADD_GLOBAL_TOOLS_TO_PATH", "false");
            // Set by `dotnet test` and by nothing else. It hands our output to the helpers MSBuild leaves running, and
            // then `dotnet new` seems to run until they end, 15 minutes later.
            Environment.SetEnvironmentVariable("MSBUILDENSURESTDOUTFORTASKPROCESSES", null);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("DOTNET_CLI_HOME", _home);
            try { Directory.Delete(_work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        [Fact]
        public async Task Projects_are_created_one_after_the_other_from_an_empty_store()
        {
            await Create("My_Shop", "angular", "postgres");
            await Create("My_Desk", "react", "sqlite");
        }

        [Fact]
        public async Task An_older_template_is_replaced_by_the_bundled_one()
        {
            await Install(OlderCopy());

            Assert.True(await DotNetCli.EnsureCommunityTemplateAsync(Bundled, forceReinstall: true));

            await AssertOnlyTheBundledOne();
            await Create("Acme", "react", "sqlserver");
        }

        [Fact]
        public async Task A_store_with_two_copies_is_repaired()
        {
            await Install(OlderCopy());
            await Install(OlderCopy(), "--force");
            Assert.Equal(2, await DotNetCli.CountCommunityInstallsAsync());

            await Create("Acme", "react", "sqlite");

            await AssertOnlyTheBundledOne();
        }

        // What "Create" in the dialog does, without Visual Studio's own parts.
        private async Task Create(string name, string frontend, string database)
        {
            Assert.True(await DotNetCli.EnsureCommunityTemplateAsync(Bundled, forceReinstall: false));

            var dir = Path.Combine(_work, name);
            var result = await DotNetCli.ScaffoldAsync(name, dir, frontend, database, "#0f766e");

            Assert.True(result.Code == 0, result.StdOut + result.StdErr);
            var client = name.ToLowerInvariant() + (frontend == "angular" ? ".angular.client" : ".client");
            Assert.True(Directory.Exists(Path.Combine(dir, client)), "no " + client);
            Assert.True(File.Exists(Path.Combine(dir, name + ".slnx")));

            // The first administrator has to get through the sign-in form, which takes no underscore after the @.
            var settings = File.ReadAllText(Path.Combine(dir, name + ".Server", "appsettings.Development.json"));
            var mail = Regex.Match(settings, "\"Email\": \"(?<mail>[^\"]+)\"").Groups["mail"].Value;
            Assert.Matches(@"^admin@[a-z0-9-]+(\.[a-z0-9-]+)+$", new MailAddress(mail).Address);
            Assert.Contains(mail, File.ReadAllText(Path.Combine(dir, "README.md")));
        }

        private static async Task Install(string package, string option = "")
        {
            var result = await DotNetCli.RunAsync("new install \"" + package + "\" " + option);
            Assert.True(result.Code == 0, result.StdOut + result.StdErr);
        }

        private static async Task AssertOnlyTheBundledOne()
        {
            Assert.Equal(1, await DotNetCli.CountCommunityInstallsAsync());
            var version = Regex.Match(Path.GetFileName(Bundled), @"\d+\.\d+\.\d+").Value;
            Assert.Contains("Version: " + version, (await DotNetCli.RunAsync("new uninstall")).StdOut);
        }

        // The bundled package under an older version number, so the test needs no network.
        private string OlderCopy()
        {
            var copy = Path.Combine(_work, "NetForge.Templates.0.0.1.nupkg");
            if (File.Exists(copy)) return copy;
            File.Copy(Bundled, copy);
            using (var zip = ZipFile.Open(copy, ZipArchiveMode.Update))
            {
                var nuspec = zip.Entries.Single(e => e.FullName.EndsWith(".nuspec"));
                string text;
                using (var reader = new StreamReader(nuspec.Open())) text = reader.ReadToEnd();
                var name = nuspec.FullName;
                nuspec.Delete();
                using (var writer = new StreamWriter(zip.CreateEntry(name).Open()))
                    writer.Write(Regex.Replace(text, "<version>[^<]+</version>", "<version>0.0.1</version>"));
            }
            return copy;
        }
    }
}
