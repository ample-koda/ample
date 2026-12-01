using System.Windows.Controls;
using Ample.Docs;
using Ample.Language;

namespace Ample.Stairway.Tests;

/// <summary>F5: a "jam" item of a component layout is the button for a Notes property.</summary>
public sealed class JamButtonTests
{
    [Fact]
    public void A_jam_item_asks_for_the_button_of_its_notes_property_only()
    {
        List<string> asked = [];
        Exception? failed = null;
        Thread thread = new(() =>
        {
            try
            {
                ComponentDefinition definition = Sample();
                ComponentUiNode Jam(string property) => new("jam", property, null, null, null, [], 1, 1, 1);
                ComponentLayout.Build(definition, [Jam("melody"), Jam("level")], new Dictionary<string, string>(), _ => { }, jam: name =>
                {
                    asked.Add(name);
                    return new Button();
                });
            }
            catch (Exception exception)
            {
                failed = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failed);
        Assert.Equal(["melody"], asked);
    }

    private static ComponentDefinition Sample()
    {
        SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        string text = "composition \"s\" { ample 1  tempo 100 }\n"
            + "component demo.hook version 1.0.0 current {\n"
            + "  id \"demo.hook\"\n"
            + "\n"
            + "  #[Editor(jam)]\n"
            + "  property melody: Notes\n"
            + "\n"
            + "  property level: Int = 1\n"
            + "\n"
            + "  output notes: Notes\n"
            + "\n"
            + "  process {\n"
            + "    emit melody\n"
            + "  }\n"
            + "}\n";
        return Parser.Parse(text, spec).Components.Single();
    }
}
