using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A brush, pen or geometry kept in a static belongs to the thread that first touched its type unless it is frozen; a test that calls a static helper of the type
/// on a pool thread then makes every later render of it fail on the UI thread ("a DependencyObject that belongs to a different thread than its parent Freezable").
/// </summary>
public sealed class StaticFreezableTests
{
    [Fact]
    public void A_knob_type_first_touched_off_the_ui_thread_still_draws()
    {
        // the type initializer runs on this pool thread, as in DashboardMathTests
        Assert.Equal(0.5, KnobControl.Drag(0.5, 0, false));
        Assert.Empty(Open(typeof(KnobControl)));
    }

    [Fact]
    public void No_static_brush_pen_or_geometry_of_the_studio_is_left_unfrozen()
    {
        List<string> open = [];
        WpfThread.Run(() =>
        {
            foreach (Type type in typeof(KnobControl).Assembly.GetTypes())
            {
                if (type.ContainsGenericParameters) continue;
                try { RuntimeHelpers.RunClassConstructor(type.TypeHandle); }
                catch (TypeInitializationException) { continue; }   // a type that needs more than this thread; not a static brush question
                open.AddRange(Open(type));
            }
        });
        Assert.True(open.Count == 0, "static and not frozen: " + string.Join(", ", open));
    }

    private static IEnumerable<string> Open(Type type)
    {
        const BindingFlags All = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
        foreach (FieldInfo field in type.GetFields(All))
        {
            if (field.IsLiteral || field.FieldType.ContainsGenericParameters) continue;
            object? value;
            try { value = field.GetValue(null); }
            catch (Exception ex) when (ex is TargetInvocationException or TypeInitializationException) { continue; }

            IEnumerable<object?> values = value switch
            {
                Freezable one => [one],
                System.Collections.IDictionary map => map.Values.Cast<object?>(),
                System.Collections.IEnumerable many when value is not string => many.Cast<object?>(),
                _ => [],
            };
            foreach (object? item in values)
            {
                // a pair or record in a table (a tint's fill and frame) is looked into one level
                const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                IEnumerable<object?> parts = item switch
                {
                    Freezable => [item],
                    null or string => [],
                    _ => item.GetType().GetFields(Fields).Select(f => f.GetValue(item)),
                };
                if (parts.OfType<Freezable>().Any(f => !f.IsFrozen))
                {
                    yield return type.Name + "." + field.Name;
                    break;
                }
            }
        }
    }
}
