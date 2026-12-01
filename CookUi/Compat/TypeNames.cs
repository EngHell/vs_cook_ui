using System;

namespace CookUi.Compat;

/// <summary>
/// Recognizes other mods' types by full name, so compat code never references their DLLs and
/// keeps loading when they're absent or change.
/// </summary>
internal static class TypeNames
{
    /// <summary>Whether <paramref name="obj"/> is of the named type or derives from it.</summary>
    public static bool IsA(object obj, string fullName) => Find(obj.GetType(), fullName) != null;

    /// <summary>The named type among <paramref name="type"/> and its base types, or null.</summary>
    public static Type? Find(Type type, string fullName)
    {
        for (Type? t = type; t != null; t = t.BaseType)
        {
            if (t.FullName == fullName) return t;
        }
        return null;
    }
}
