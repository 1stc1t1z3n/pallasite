using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>What the core says for the features (ADR-008); the texts of each feature are in its own project</summary>
    public static class Features
    {
        /// <summary>A feature that was asked and failed: the answer is no</summary>
        public static readonly Text Refused = new("features.refused",
            "Agora não é possível. Tenta outra vez mais tarde.",
            "Not possible right now. Try again later.");
    }
}
