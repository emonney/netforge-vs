using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace NetForge.VsExtension.Tests
{
    /// <summary>Opens the finished .vsix, the file people install, and the template package inside it.</summary>
    public sealed class VsixTests
    {
        private static readonly string Root = FindRoot();
        private static readonly Lazy<Dictionary<string, byte[]>> Files = new Lazy<Dictionary<string, byte[]>>(ReadVsix);

        [Fact]
        public void It_holds_the_template_of_its_own_version_and_nothing_foreign()
        {
            var names = Files.Value.Keys.Where(n => !n.Contains("!")).ToArray();

            var template = Assert.Single(names, n => n.EndsWith(".nupkg"));
            Assert.Equal("Templates/NetForge.Templates." + Version() + ".nupkg", template);
            Assert.Contains("LICENSE", names);
            Assert.Contains("NetForge.VsExtension.dll", names);
            Assert.DoesNotContain(names, n => Regex.IsMatch(n, @"xunit|Tests\.dll|testhost|\.pdb$", RegexOptions.IgnoreCase));
        }

        [Fact]
        public void The_template_inside_says_the_same_version()
        {
            var nuspec = Files.Value.Single(f => f.Key.EndsWith("NetForge.Templates.nuspec")).Value;

            Assert.Contains("<version>" + Version() + "</version>", Encoding.UTF8.GetString(nuspec));
        }

        // A path can be written with one, two or four backslashes (JSON, and JSON inside a debug file) or with slashes,
        // and in one or two bytes a letter. Searching for the usual spelling alone finds none of the others.
        private static readonly Regex PersonalPath = new Regex(
            @"[a-z]:[\\/]+users[\\/]+(?!public\b|<|%|\{|\$|you\b|me\b)[\w.-]+|(?<![\w.])/(home|Users)/(?!runner\b|<|\$|\{|you\b|me\b|vscode\b|app\b)[\w.-]+/",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        [Theory]
        [InlineData(@"C:\Users\someone\source")]
        [InlineData(@"{""documents"":{""C:\\Users\\someone\\source\\*""")]
        [InlineData("file:///C:/Users/someone/x")]
        [InlineData("/home/someone/x")]
        public void The_search_for_personal_paths_knows_every_spelling(string text)
        {
            Assert.NotEmpty(PersonalPathsIn(Encoding.UTF8.GetBytes(text)));
            Assert.NotEmpty(PersonalPathsIn(Encoding.Unicode.GetBytes(text)));
        }

        [Fact]
        public void No_file_names_the_machine_it_was_built_on() =>
            Assert.Empty(Files.Value.SelectMany(f => PersonalPathsIn(f.Value).Select(hit => f.Key + ": " + hit)));

        [Fact]
        public void What_people_read_offers_only_what_there_is()
        {
            var listing = File.ReadAllText(Path.Combine(Root, "README.md")) + Encoding.UTF8.GetString(Files.Value["extension.vsixmanifest"]);
            var texts = Files.Value.Where(f => f.Key.EndsWith(".md")).Select(f => Encoding.UTF8.GetString(f.Value))
                .Concat(Directory.GetFiles(Path.Combine(Root, "UI"), "*.xaml").Select(File.ReadAllText)).Concat(new[] { listing });

            // Our own service that builds an app is closed, and prices are only on the website.
            Assert.All(texts, text => Assert.DoesNotMatch(@"ebenmonney\.com/ai\b|senior\s+developer|builds\s+(it|the whole thing)\s+for\s+you", text));
            Assert.DoesNotMatch(@"[$€£]\s?\d", listing);
        }

        private static IEnumerable<string> PersonalPathsIn(byte[] bytes)
        {
            var text = Encoding.GetEncoding(28591).GetString(bytes);
            return new[] { text, text.Replace("\0", "") }.SelectMany(t => PersonalPath.Matches(t).Cast<Match>()).Select(m => m.Value).Distinct();
        }

        private static string Version() =>
            XDocument.Load(Path.Combine(Root, "source.extension.vsixmanifest")).Descendants().Single(e => e.Name.LocalName == "Identity").Attribute("Version").Value;

        private static Dictionary<string, byte[]> ReadVsix()
        {
            var vsix = Path.Combine(Root, "bin", "Release", "net48", "NetForge.VsExtension.vsix");
            Assert.True(File.Exists(vsix), "Build the extension first, as the README says: there is no " + vsix);
            var files = new Dictionary<string, byte[]>();
            Read(File.ReadAllBytes(vsix), "", files);
            return files;
        }

        private static void Read(byte[] package, string prefix, Dictionary<string, byte[]> files)
        {
            using (var zip = new ZipArchive(new MemoryStream(package)))
                foreach (var entry in zip.Entries.Where(e => e.Name.Length > 0))
                {
                    var content = new MemoryStream();
                    using (var stream = entry.Open()) stream.CopyTo(content);
                    files[prefix + Uri.UnescapeDataString(entry.FullName)] = content.ToArray();
                    if (entry.Name.EndsWith(".nupkg")) Read(content.ToArray(), entry.Name + "!", files);
                }
        }

        private static string FindRoot([CallerFilePath] string here = null) => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here), "..", ".."));
    }
}
