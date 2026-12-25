using Autodesk.Revit.DB;
using Gordium.Revit.Reading;

namespace Gordium.Revit.Addin;

/// <summary>Revit's side of <see cref="HeldDocument"/> (GOD-227): a Document held from earlier asked only whether it is
/// still open before it is compared, since Revit throws InvalidObjectException comparing a closed one.</summary>
internal static class Held
{
    /// <summary>Whether <paramref name="held"/> is still open and is <paramref name="doc"/>.</summary>
    internal static bool Is(Document? held, Document doc) => HeldDocument.Is(held, doc, d => d.IsValidObject, (a, b) => a.Equals(b));

    /// <summary>Whether what is held for <paramref name="held"/> goes as <paramref name="closing"/> closes.</summary>
    internal static bool LetGo(Document? held, Document closing) =>
        HeldDocument.LetGo(held, closing, d => d.IsValidObject, (a, b) => a.Equals(b));
}
