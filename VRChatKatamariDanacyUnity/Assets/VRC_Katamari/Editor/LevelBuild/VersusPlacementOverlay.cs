using System;
using System.Collections.Generic;
using VRCKatamari.Versus;

namespace VRCKatamari.Editor.LevelBuild
{
    /// <summary>
    /// The versus corrections applied to a parsed reference placement document: the
    /// collision fixes of <see cref="VersusLevelRules"/> and the round length.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A reference level's placement file is read-only here and is regenerated outside the
    /// repository, so the corrections are an overlay on the in-memory document, not an edit of
    /// the file. The importer applies it after it has validated the file as written, and the
    /// hub's parity audit applies the same call to the document it re-reads, so both see the
    /// same solids: one implementation, two callers.
    /// </para>
    /// <para>
    /// Re-running is harmless: the added box is found by its id and the removed collision is
    /// already "none".
    /// </para>
    /// </remarks>
    internal static class VersusPlacementOverlay
    {
        /// <summary>Appended to a prop's item id to name the collision box added for it.</summary>
        internal const string HitIdSuffix = "_hit";

        internal sealed class Result
        {
            public bool Applies;
            public int BoxesAdded;
            public int BoxesPresent;
            public int CollisionRemoved;
            public int CollisionAlreadyOff;
            public readonly List<string> Notes = new List<string>();
        }

        internal static Result Apply(PlacementV2Document doc)
        {
            var result = new Result();
            if (doc == null || doc.Meta == null) return result;
            if (VersusLevelRules.CoreInitTableFor(doc.Meta.Id) == null) return result;
            result.Applies = true;

            var existing = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < doc.Solids.Length; i++)
            {
                if (doc.Solids[i] != null && doc.Solids[i].Id != null) existing.Add(doc.Solids[i].Id);
            }

            var added = new List<PlacementV2Solid>();
            for (int i = 0; i < doc.Props.Length; i++)
            {
                PlacementV2Prop prop = doc.Props[i];
                if (prop == null) continue;
                if (VersusLevelRules.ActionForDef(prop.Def) != VersusLevelRules.ActionAddCollisionBox) continue;
                if (prop.Position == null || prop.Position.Length != 3 || prop.Aabb == null || prop.Aabb.Length != 3)
                {
                    result.Notes.Add("prop '" + prop.ItemId + "' needs a collision box but has no position/aabb; skipped");
                    continue;
                }

                string id = prop.ItemId + HitIdSuffix;
                if (existing.Contains(id)) { result.BoxesPresent++; continue; }
                added.Add(new PlacementV2Solid
                {
                    Id = id,
                    Kind = "reference",
                    Role = "box",
                    Shape = "box",
                    Center = (float[])prop.Position.Clone(),
                    Size = (float[])prop.Aabb.Clone(),
                    RotationQuat = prop.RotationQuat != null && prop.RotationQuat.Length == 4
                        ? (float[])prop.RotationQuat.Clone()
                        : new[] { 0f, 0f, 0f, 1f },
                    Collision = "box",
                    Absorbable = false,
                    Support = false,
                    ProxySource = "manual",
                    Visible = false,
                    HitOnAreaNo = prop.HitOnAreaNo,
                    Notes = "versus overlay: collision for " + prop.ItemId + " (" + prop.Def + ")"
                });
                existing.Add(id);
            }

            if (added.Count > 0)
            {
                var all = new PlacementV2Solid[doc.Solids.Length + added.Count];
                Array.Copy(doc.Solids, all, doc.Solids.Length);
                for (int i = 0; i < added.Count; i++) all[doc.Solids.Length + i] = added[i];
                doc.Solids = all;
                result.BoxesAdded = added.Count;
            }

            for (int i = 0; i < doc.Solids.Length; i++)
            {
                PlacementV2Solid solid = doc.Solids[i];
                if (solid == null) continue;
                if (VersusLevelRules.ActionForDef(solid.Def) != VersusLevelRules.ActionRemoveCollision) continue;
                if (string.Equals(solid.Collision, "none", StringComparison.Ordinal)) { result.CollisionAlreadyOff++; continue; }
                solid.Collision = "none";
                result.CollisionRemoved++;
            }

            if (result.BoxesAdded + result.BoxesPresent == 0)
                result.Notes.Add("the collision rule for the store (MonoID " + VersusLevelRules.MonoConvenienceStore + ") matched no prop");
            if (result.CollisionRemoved + result.CollisionAlreadyOff == 0)
                result.Notes.Add("the no-collision rule for the grass platform (MonoID " + VersusLevelRules.MonoGreenPlatform + ") matched no solid");

            doc.Meta.TimeLimitS = VersusLevelRules.RoundSeconds;
            doc.Meta.HasTimeLimit = true;
            return result;
        }
    }
}
