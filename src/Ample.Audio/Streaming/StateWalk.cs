using System.Reflection;
using System.Runtime.CompilerServices;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    /// <summary>
    /// The whole state of a 2.0 twin (Pulse checkpoints): every value a frame can change, found by walking the twin's own objects. A field that is set once
    /// (readonly and not an array or an object of this assembly), a record (the values the twin was made from), a text and a function are left out; arrays and
    /// objects of this assembly are walked; anything else is refused, so a new kind of state cannot be missed without a test failing.
    /// </summary>
    internal static class StateWalk
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        public static long[] Save(object root) => StateIo.Save(io => Walk(root, io));

        public static void Restore(object root, long[] state) => StateIo.Restore(state, io => Walk(root, io));

        private static void Walk(object root, StateIo io) => Object(root, io, new HashSet<object>(ReferenceEqualityComparer.Instance));

        private static void Object(object o, StateIo io, HashSet<object> seen)
        {
            if (!seen.Add(o)) return;
            for (Type? t = o.GetType(); t is not null && t != typeof(object); t = t.BaseType)
            {
                foreach (FieldInfo field in t.GetFields(Fields))
                {
                    Type type = field.FieldType;
                    if (field.IsDefined(typeof(NotStateAttribute), true)) continue;   // set once, never written by a frame (a table, the notes)
                    // a readonly number (also a nullable one, such as a fixed gain or none) is a setting made with the object, not state
                    Type plain = Nullable.GetUnderlyingType(type) ?? type;
                    if (Skipped(type) || (field.IsInitOnly && (plain.IsPrimitive || plain.IsEnum))) continue;
                    if (type.IsPrimitive || type.IsEnum || (type.IsValueType && Own(type)))
                    {
                        object? boxed = field.GetValue(o);
                        object value = Value(boxed!, io, seen);
                        if (io.Loading) field.SetValue(o, value);
                        continue;
                    }

                    if (type.IsValueType) throw new NotSupportedException($"{t.Name}.{field.Name}: a value of type {type.Name} is not saved");
                    Reference(field.GetValue(o), io, seen, $"{t.Name}.{field.Name}");
                }
            }
        }

        // a primitive, an enum or a struct of this assembly or a value tuple: read or written, the (new) value returned
        private static object Value(object boxed, StateIo io, HashSet<object> seen)
        {
            switch (boxed)
            {
                case double d:
                    io.Io(ref d);
                    return d;
                case long l:
                    io.Io(ref l);
                    return l;
                case float fl:
                    {
                        // a float twin (the Freeverb room): its bits, so the state comes back exactly
                        int bits = BitConverter.SingleToInt32Bits(fl);
                        io.Io(ref bits);
                        return BitConverter.Int32BitsToSingle(bits);
                    }
                case int i:
                    io.Io(ref i);
                    return i;
                case bool b:
                    io.Io(ref b);
                    return b;
                case uint u:
                    {
                        long v = u;
                        io.Io(ref v);
                        return (uint)v;
                    }

                case ulong ul:
                    {
                        long v = unchecked((long)ul);
                        io.Io(ref v);
                        return unchecked((ulong)v);
                    }

                case short sh:
                    {
                        long v = sh;
                        io.Io(ref v);
                        return (short)v;
                    }

                case ushort us:
                    {
                        long v = us;
                        io.Io(ref v);
                        return (ushort)v;
                    }

                case byte by:
                    {
                        long v = by;
                        io.Io(ref v);
                        return (byte)v;
                    }

                case sbyte sb:
                    {
                        long v = sb;
                        io.Io(ref v);
                        return (sbyte)v;
                    }

                case Enum e:
                    {
                        long v = Convert.ToInt64(e, System.Globalization.CultureInfo.InvariantCulture);
                        io.Io(ref v);
                        return Enum.ToObject(e.GetType(), v);
                    }

                default:
                    {
                        Type type = boxed.GetType();
                        if (type.IsPrimitive) throw new NotSupportedException($"a value of type {type.Name} is not saved");
                        foreach (FieldInfo field in type.GetFields(Fields))
                        {
                            if (Skipped(field.FieldType)) continue;
                            object? inner = field.GetValue(boxed);
                            if (field.FieldType.IsValueType)
                            {
                                object value = Value(inner!, io, seen);
                                if (io.Loading) field.SetValue(boxed, value);
                            }
                            else
                            {
                                Reference(inner, io, seen, $"{type.Name}.{field.Name}");
                            }
                        }

                        return boxed;
                    }
            }
        }

        private static void Reference(object? value, StateIo io, HashSet<object> seen, string where)
        {
            if (value is null) return;   // the twin of the same shape has null there too (the count of values would differ otherwise)
            if (value is Array array)
            {
                if (!seen.Add(array)) return;
                Type element = array.GetType().GetElementType()!;
                if (Skipped(element)) return;
                for (int i = 0; i < array.Length; i++)
                {
                    object? item = array.GetValue(i);
                    if (element.IsValueType)
                    {
                        object v = Value(item!, io, seen);
                        if (io.Loading) array.SetValue(v, i);
                    }
                    else
                    {
                        Reference(item, io, seen, where + "[]");
                    }
                }

                return;
            }

            if (!Own(value.GetType())) throw new NotSupportedException($"{where}: an object of type {value.GetType().Name} is not saved");
            Object(value, io, seen);
        }

        // a text, a function or a record (the values the twin was made from, never changed by a frame)
        private static bool Skipped(Type type) =>
            type == typeof(string) || typeof(Delegate).IsAssignableFrom(type) || type == typeof(Type) || IsRecord(type);

        private static bool IsRecord(Type type) =>
            !type.IsValueType && type.GetProperty("EqualityContract", BindingFlags.Instance | BindingFlags.NonPublic) is not null;

        private static bool Own(Type type) =>
            type.Assembly == typeof(StateWalk).Assembly || (type.IsValueType && type.IsGenericType && typeof(ITuple).IsAssignableFrom(type));
    }
}

/// <summary>
/// A field that a frame never writes: the walk of a twin's state (<see cref="StreamingEffects.StateWalk"/>) leaves it out. For an array set once and shared or
/// read only (a table, the notes of the take, a curve worked out ahead).
/// </summary>
[AttributeUsage(AttributeTargets.Field, Inherited = true)]
internal class NotStateAttribute : Attribute
{
}
