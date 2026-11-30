using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Ample.Stairway.Tests;

/// <summary>A menu item reports its shortcut to UI Automation as its AcceleratorKey, the same text the menu shows (Z11).</summary>
public sealed class MenuKeysTests
{
    private static void OnSta(Action body)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    private static string Accelerator(MenuItem item) => UIElementAutomationPeer.CreatePeerForElement(item).GetAcceleratorKey();

    [Fact]
    public void A_menu_item_reports_the_keys_of_its_command_as_its_accelerator_key() => OnSta(() =>
    {
        MenuItem view = new() { Header = "_View" };
        MenuItem redux = new() { Header = "AMPLE _Redux", Tag = "keys:redux" };
        view.Items.Add(redux);
        MenuKeys.Show(view, id => id == "redux" ? "Ctrl+Alt+J" : string.Empty);
        Assert.Equal("Ctrl+Alt+J", redux.InputGestureText);
        Assert.Equal("Ctrl+Alt+J", Accelerator(redux));
    });

    [Fact]
    public void A_changed_or_removed_shortcut_changes_the_accelerator_key_too() => OnSta(() =>
    {
        MenuItem redux = new() { Header = "AMPLE _Redux", Tag = "keys:redux" };
        MenuKeys.Show(redux, _ => "Ctrl+Alt+J");
        MenuKeys.Show(redux, _ => "Ctrl+Shift+R");
        Assert.Equal("Ctrl+Shift+R", Accelerator(redux));
        MenuKeys.Show(redux, _ => string.Empty);
        Assert.Equal(string.Empty, Accelerator(redux));
    });

    [Fact]
    public void An_item_with_keys_written_in_the_xaml_reports_them_and_an_item_without_a_tag_keeps_its_text() => OnSta(() =>
    {
        MenuItem fixedKeys = new() { Header = "_Close", InputGestureText = "Ctrl+F4" };
        MenuKeys.Show(fixedKeys, _ => "Ctrl+Alt+J");
        Assert.Equal("Ctrl+F4", fixedKeys.InputGestureText);   // no Tag: the key map does not touch it
        Assert.Equal("Ctrl+F4", Accelerator(fixedKeys));
    });
}
