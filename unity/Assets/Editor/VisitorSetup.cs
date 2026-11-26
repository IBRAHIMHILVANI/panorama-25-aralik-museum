using UnityEngine;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Scene generation's entry points for people. Who plays each role, how they
    /// are dressed and how they move is decided by <see cref="CharacterCast"/>.
    /// </summary>
    internal static class VisitorSetup
    {
        /// <summary>
        /// Adds the player's figure under the object that carries the character controller.
        /// It stands on the owner's origin, faces its forward axis and takes its layer.
        /// </summary>
        public static VisitorWalk AddVisitor(Transform owner)
        {
            var visitor = CharacterCast.Add(owner, 0);
            visitor.name = "01 – Museum visitor";
            return visitor;
        }

        /// <summary>
        /// Adds the person who waits at a story site. <paramref name="role"/> is the row of
        /// CharacterCast.Cast that plays them: the generator reads it from Quest.Keepers (the row with
        /// the site's action and number), never from the site number. Role 0 is the visitor.
        /// </summary>
        public static VisitorWalk AddGuide(Transform anchor, int role)
        {
            if (role <= 0) throw new System.ArgumentOutOfRangeException(nameof(role), "Role 0 is the visitor; a guide plays role 1 or above.");
            var guide = CharacterCast.Add(anchor, role);
            guide.name = (anchor.parent ? anchor.parent.name : anchor.name) + " · visitor guide";
            return guide;
        }

        /// <summary>
        /// SEAM: adds a figure of the cast that stands at no site (young Halil in the 1920 set).
        /// <paramref name="role"/> is a row of CharacterCast.Cast; Quest.Keepers names the row of each person.
        /// </summary>
        public static VisitorWalk AddFigure(Transform anchor, int role)
        {
            if (role <= 0) throw new System.ArgumentOutOfRangeException(nameof(role), "Role 0 is the visitor; a figure of the cast plays role 1 or above.");
            var figure = CharacterCast.Add(anchor, role);
            figure.name = anchor.name + " · figure";
            return figure;
        }

        /// <summary>
        /// Used by the archive stage before a build: makes sure every skinned slot of an
        /// already generated visitor draws with a URP Lit material. Returns the slots replaced.
        /// </summary>
        public static int UseUniversalMaterials(Transform owner) => CharacterCast.Repair(owner);
    }
}
