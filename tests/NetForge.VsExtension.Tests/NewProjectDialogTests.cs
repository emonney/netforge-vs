using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using NetForge.VsExtension.Core;
using NetForge.VsExtension.UI;
using Xunit;

namespace NetForge.VsExtension.Tests
{
    /// <summary>Opens the real dialog and fills it in: what it refuses, and what it hands to <c>dotnet new</c>.</summary>
    public sealed class NewProjectDialogTests
    {
        [Theory]
        [InlineData("MyApp", true)]
        [InlineData("My_Shop2", true)]
        [InlineData("2Fast", false)]
        [InlineData("my-app", false)]
        [InlineData("My.App", false)]
        [InlineData("", false)]
        public void Create_needs_a_name_the_template_can_use(string name, bool allowed) =>
            With(d =>
            {
                Box(d, "TxtName").Text = name;
                AssertCreate(d, allowed);
            });

        [Theory]
        [InlineData("", true)]
        [InlineData("#0f766e", true)]
        [InlineData("teal", true)]
        [InlineData("blurple", false)]
        [InlineData("#12345", false)]
        [InlineData("#0f766e\" --frontend \"angular", false)]
        public void Create_needs_a_colour_that_is_one(string colour, bool allowed) =>
            With(d =>
            {
                Box(d, "TxtBrandColor").Text = colour;
                AssertCreate(d, allowed);
            });

        [Fact]
        public void Create_needs_a_folder_that_exists_and_has_room() =>
            With(d =>
            {
                Box(d, "TxtLocation").Text = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
                AssertCreate(d, false);

                var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nfvs-" + Guid.NewGuid().ToString("N"))).FullName;
                try
                {
                    Directory.CreateDirectory(Path.Combine(folder, "Taken", "something"));
                    Box(d, "TxtLocation").Text = folder;
                    Box(d, "TxtName").Text = "Taken";
                    AssertCreate(d, false);
                    Box(d, "TxtName").Text = "Free";
                    AssertCreate(d, true);
                }
                finally { Directory.Delete(folder, true); }
            });

        [Fact]
        public void A_theme_is_offered_for_React_only() =>
            With(d =>
            {
                var theme = (FrameworkElement)d.FindName("ThemePanel");
                Assert.Equal(Visibility.Visible, theme.Visibility);
                Choose(d, "CboFrontend", "angular");
                Assert.Equal(Visibility.Collapsed, theme.Visibility);
            });

        [Theory]
        [InlineData("react", "ocean", "teal", "ocean", "#008080")]
        [InlineData("angular", "ocean", "teal", "", "#008080")]
        [InlineData("react", "", "", "", "")]
        public void Create_hands_over_what_was_chosen(string frontend, string theme, string colour, string expectedTheme, string expectedColour) =>
            With(d =>
            {
                Choose(d, "CboTheme", theme);
                Choose(d, "CboFrontend", frontend);
                Choose(d, "CboDatabase", "postgres");
                Box(d, "TxtName").Text = " My_Shop ";
                Box(d, "TxtBrandColor").Text = colour;

                ((Button)d.FindName("BtnPrimary")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

                Assert.Equal(new[] { "My_Shop", frontend, "postgres", expectedTheme, expectedColour },
                    new[] { d.ProjectName, d.Frontend, d.Database, d.BrandTheme, d.BrandColor });
            });

        [Fact]
        public void Every_choice_in_the_dialog_is_one_the_bundled_template_takes() =>
            With(d =>
            {
                Assert.Equal(ChoicesOf("frontend"), TagsOf(d, "CboFrontend"));
                Assert.Equal(ChoicesOf("database"), TagsOf(d, "CboDatabase"));
                Assert.Equal(ChoicesOf("brandTheme").Except(new[] { "default" }), TagsOf(d, "CboTheme").Except(new[] { "" }));
            });

        private static string[] TagsOf(FrameworkElement d, string box) =>
            ((ComboBox)d.FindName(box)).Items.Cast<ComboBoxItem>().Select(i => (string)i.Tag).OrderBy(t => t).ToArray();

        private static string[] ChoicesOf(string parameter)
        {
            using (var zip = ZipFile.OpenRead(DotNetCli.FindBundledTemplate()))
            using (var reader = new StreamReader(zip.GetEntry("content/.template.config/template.json").Open()))
            {
                dynamic json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(reader.ReadToEnd());
                object[] choices = json["symbols"][parameter]["choices"];
                return choices.Select(c => (string)((dynamic)c)["choice"]).OrderBy(c => c).ToArray();
            }
        }

        private static TextBox Box(FrameworkElement d, string name) => (TextBox)d.FindName(name);

        private static void Choose(FrameworkElement d, string box, string tag)
        {
            var combo = (ComboBox)d.FindName(box);
            combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().Single(i => (string)i.Tag == tag);
        }

        private static void AssertCreate(FrameworkElement d, bool allowed)
        {
            var text = ((TextBlock)d.FindName("ValidationText")).Text;
            Assert.True(allowed == ((Button)d.FindName("BtnPrimary")).IsEnabled, "Create is " + (allowed ? "off: " + text : "on"));
            Assert.Equal(allowed, text.Length == 0);
        }

        // Shown as the extension shows it (a dialog result can only be set then), off the screen, on a thread WPF accepts.
        private static void With(Action<NewProjectDialog> check)
        {
            ExceptionDispatchInfo failure = null;
            var thread = new Thread(() =>
            {
                var dialog = new NewProjectDialog { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, ShowActivated = false, ShowInTaskbar = false };
                dialog.ContentRendered += (s, e) =>
                {
                    try
                    {
                        Box(dialog, "TxtLocation").Text = Path.GetTempPath();
                        Box(dialog, "TxtName").Text = "Nf" + Guid.NewGuid().ToString("N");
                        check(dialog);
                    }
                    catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
                    if (dialog.IsVisible) dialog.Close();
                };
                try { dialog.ShowDialog(); }
                catch (Exception ex) { failure = failure ?? ExceptionDispatchInfo.Capture(ex); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "the dialog didn't close");
            failure?.Throw();
        }
    }
}
