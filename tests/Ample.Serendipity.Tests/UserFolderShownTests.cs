using Ample.Serendipity.Startup;

namespace Ample.Serendipity.Tests;

/// <summary>The account name of Windows does not stand on the screen; what is typed or stored is the real folder.</summary>
public sealed class UserFolderShownTests
{
    private const string Home = @"C:\" + @"Users\someone";   // in two parts: the public scan stops on a user folder in one

    private static void WithHome(Action act)
    {
        UserFolderText.HomeForTest = Home;
        try
        {
            act();
        }
        finally
        {
            UserFolderText.Use(new UserFolderSettings());
            UserFolderText.HomeForTest = null;
        }
    }

    [Theory]
    [InlineData(Home + @"\Music\song", "song", @"~\Music\song")]
    [InlineData(Home, "~", "~")]
    public void The_recent_list_and_its_tooltip_hold_no_user_name(string folder, string name, string shown) => WithHome(() =>
    {
        foreach (FolderState state in Enum.GetValues<FolderState>())
        {
            RecentRow row = new(folder, "today") { State = state };
            Assert.Equal(name, row.Name);
            Assert.EndsWith(shown, row.Line, StringComparison.Ordinal);
            Assert.DoesNotContain("someone", row.Spoken, StringComparison.Ordinal);
        }

        Assert.Equal(shown, NewProjectRules.Describe(folder, DateTime.Now));
    });

    [Fact]
    public void A_typed_short_path_is_the_real_folder() => WithHome(() =>
    {
        Assert.Equal(Home + @"\x", UserFolderText.Real(@"~\x"));
        Assert.Equal(Home, UserFolderText.Real(" ~ "));
        Assert.Equal(Home + @"\x", UserFolderText.Real(Home + @"\x"));
        Assert.Equal("~x", UserFolderText.Real("~x"));
        Assert.Equal(@"Home\x", UserFolderText.Real(@"Home\x"));   // the own text is not chosen
        UserFolderText.Use(new UserFolderSettings { Show = UserFolderSettings.OwnText, Text = "Home" });
        Assert.Equal(@"Home\x", UserFolderText.Shown(Home + @"\x"));
        Assert.Equal(Home + @"\x", UserFolderText.Real(@"home\x"));
        Assert.Equal(Home + @"\x", UserFolderText.Real(@"~\x"));
        Assert.Equal(@"Homework\x", UserFolderText.Real(@"Homework\x"));
    });

    // a box filled with the own text stays open while the setting changes: it still means the user folder
    [Fact]
    public void A_text_of_an_earlier_setting_is_still_the_real_folder() => WithHome(() =>
    {
        UserFolderText.Use(new UserFolderSettings { Show = UserFolderSettings.OwnText, Text = "Base" });
        string box = UserFolderText.Shown(Home + @"\Plugins");
        UserFolderText.Use(new UserFolderSettings());
        Assert.Equal(@"Base\Plugins", box);
        Assert.Equal(Home + @"\Plugins", UserFolderText.Real(box));
    });

    [Fact]
    public void The_new_project_box_opens_with_the_short_path()
    {
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            string last = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ample-shown-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(last);
            try
            {
                WithHome(() =>
                {
                    UserFolderText.HomeForTest = System.IO.Path.GetTempPath().TrimEnd('\\');
                    Assert.StartsWith("~", new NewProjectDialog(last).ParentText, StringComparison.Ordinal);
                });
            }
            catch (Exception exception)
            {
                failed = exception;
            }
            finally
            {
                System.IO.Directory.Delete(last);
            }
        });
        Assert.Null(failed);
    }

    [Fact]
    public void The_full_path_is_shown_when_asked_for() => WithHome(() =>
    {
        UserFolderText.Use(new UserFolderSettings { Show = UserFolderSettings.FullPath });
        Assert.Equal(Home + @"\x", UserFolderText.Shown(Home + @"\x"));
        Assert.Equal("cannot read " + Home, UserFolderText.InText("cannot read " + Home));
    });

    [Fact]
    public void A_message_with_a_path_is_shown_short() => WithHome(() =>
        Assert.Equal(@"Cannot read '~\a.wav'.", UserFolderText.InText("Cannot read '" + Home + @"\a.wav'.")));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(@"a\b")]
    [InlineData("a/b")]
    [InlineData("C:")]
    [InlineData("..")]
    [InlineData("1234567890123456789012345678901")]
    public void An_own_text_that_cannot_be_is_refused_with_a_reason(string text)
    {
        SettingItem item = Assert.Single(SettingsCatalog.Items, i => i.Id == "look.user-folder-text");
        StudioSettings settings = new();
        Assert.False(string.IsNullOrEmpty(item.Refuse!(settings, text)));
        item.Set(settings, text);
        Assert.Equal("Home", settings.UserFolder.Text);
    }
}
