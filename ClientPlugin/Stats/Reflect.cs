using System;
using System.Reflection;

namespace ClientPlugin;

// Looks up game values by name, for the ones that may differ between game versions. A value
// that isn't there makes the reader null, and that one stat is left out; the plugin still
// compiles and runs. Only fixed type and member names are looked up, read-only.
internal static class Reflect
{
    private const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    public static Type FindType(string fullName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type type;
            try
            {
                type = assembly.GetType(fullName, false);
            }
            catch
            {
                continue;
            }

            if (type != null)
                return type;
        }

        return null;
    }

    // A static property or field.
    public static Func<object> StaticValue(string typeName, string member)
    {
        var type = FindType(typeName);
        if (type == null)
            return null;

        var property = type.GetProperty(member, Static);
        if (property != null && property.GetIndexParameters().Length == 0 && property.CanRead)
            return () => property.GetValue(null, null);

        var field = type.GetField(member, Static);
        if (field != null)
            return () => field.GetValue(null);

        return null;
    }

    // A property or field of the object a static member holds, such as MySandboxGame.Static.CPULoadSmooth.
    public static Func<object> InstanceValue(string typeName, string instance, string member)
    {
        var holder = StaticValue(typeName, instance);
        if (holder == null)
            return null;

        var type = FindType(typeName);
        var read = MemberOf(type, member);
        if (read == null)
            return null;

        return () =>
        {
            var target = holder();
            return target == null ? null : read(target);
        };
    }

    // A property or field of the given type (looked up on the object's own type when it is a subclass).
    public static Func<object, object> MemberOf(Type type, string member)
    {
        if (type == null)
            return null;

        var property = type.GetProperty(member, Instance);
        if (property != null && property.GetIndexParameters().Length == 0 && property.CanRead)
            return target => property.GetValue(target, null);

        var field = type.GetField(member, Instance);
        if (field != null)
            return target => field.GetValue(target);

        return null;
    }

    // Number or NaN for nothing.
    public static float ToFloat(object value)
    {
        if (value == null)
            return float.NaN;
        try
        {
            return Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch
        {
            return float.NaN;
        }
    }
}
