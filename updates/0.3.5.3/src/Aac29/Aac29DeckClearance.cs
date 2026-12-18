using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Rectangle = UnityEngine.Rect;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static partial class Aac29Slots
    {
        // A projected footprint stays clear as the lift moves vertically. Include the
        // nose-up fighter pose at release and all external stores actually fitted.
        private const float ClearanceMargin = .25f;

        private sealed class Footprint
        {
            internal readonly AircraftDefinition Definition;
            internal readonly WeaponMount[] Stores;
            internal readonly Rectangle Envelope;
            internal readonly Rectangle[] Sections;

            internal Footprint(Slot slot, AircraftDefinition definition, Loadout loadout)
            {
                Definition = definition;
                Stores = loadout.CourierWeapons().ToArray();
                var geometry = CourierDorsalFighter.CarriedGeometry(definition, loadout, slot == Bomber);
                if (geometry.Count == 0)
                {
                    Sections = Array.Empty<Rectangle>();
                    return;
                }

                float centerZ = (geometry.Min(piece => piece.Seated.min.z) + geometry.Max(piece => piece.Seated.max.z)) * .5f;
                float x = slot.Position.x;
                float z = slot.Position.z - (slot == Bomber ? centerZ : 0f);
                Sections = geometry.Select(piece =>
                {
                    var seated = piece.Seated;
                    var release = piece.Release;
                    return Rectangle.MinMaxRect(Mathf.Min(seated.min.x, release.min.x) + x,
                        Mathf.Min(seated.min.z, release.min.z) + z, Mathf.Max(seated.max.x, release.max.x) + x,
                        Mathf.Max(seated.max.z, release.max.z) + z);
                }).ToArray();
                Envelope = Rectangle.MinMaxRect(Sections.Min(r => r.xMin), Sections.Min(r => r.yMin),
                    Sections.Max(r => r.xMax), Sections.Max(r => r.yMax));
            }
        }

        // Cache the installed plans, so changing fuel or livery never rebuilds their geometry.
        private static readonly Dictionary<Slot, Footprint> currentFootprints = new Dictionary<Slot, Footprint>();

        internal sealed class DeckAircraft
        {
            internal readonly Slot Slot;
            internal readonly AircraftDefinition Definition;
            internal readonly Loadout Loadout;
            internal DeckAircraft BlockedBy;
            private readonly Footprint footprint;

            internal DeckAircraft(Slot slot, AircraftDefinition definition, Loadout loadout, bool current = false)
            {
                Slot = slot;
                Definition = definition;
                Loadout = loadout;
                if (!currentFootprints.TryGetValue(slot, out var cached) ||
                    cached.Definition != definition || !cached.Stores.SequenceEqual(loadout.CourierWeapons()))
                {
                    cached = new Footprint(slot, definition, loadout);
                    if (current) currentFootprints[slot] = cached;
                }
                footprint = cached;
            }

            internal bool HasGeometry => footprint.Sections.Length > 0;

            internal bool ConflictsWith(DeckAircraft other)
            {
                if (!HasGeometry || !other.HasGeometry || !Touches(footprint.Envelope, other.footprint.Envelope)) return false;
                foreach (var section in footprint.Sections)
                {
                    if (!Touches(section, other.footprint.Envelope)) continue;
                    foreach (var adjacent in other.footprint.Sections)
                        if (Touches(section, adjacent)) return true;
                }
                return false;
            }

            private static bool Touches(Rectangle a, Rectangle b) =>
                a.xMin - ClearanceMargin < b.xMax && a.xMax + ClearanceMargin > b.xMin &&
                a.yMin - ClearanceMargin < b.yMax && a.yMax + ClearanceMargin > b.yMin;
        }

        internal static List<DeckAircraft> Deck(Player player, Airbase airbase, FactionHQ hq)
        {
            var deck = new List<DeckAircraft>(Positions.Length + 1);
            foreach (var slot in Positions.Prepend(Bomber))
            {
                var definition = SelectedFighter(slot);
                if (!definition) continue;
                var loadout = Aac29FighterLoadouts.Resolve(slot, definition, player, airbase, hq);
                var aircraft = new DeckAircraft(slot, definition, loadout, true);
                aircraft.BlockedBy = Obstruction(deck, aircraft);
                deck.Add(aircraft);
            }
            return deck;
        }

        internal static DeckAircraft Obstruction(IEnumerable<DeckAircraft> deck, DeckAircraft aircraft) =>
            deck.FirstOrDefault(other => other.Slot != aircraft.Slot && DeckReady(other) && aircraft.ConflictsWith(other));

        internal static bool DeckReady(DeckAircraft aircraft) => aircraft != null && aircraft.HasGeometry && aircraft.BlockedBy == null;

        internal static string PositionName(Slot slot) => slot == Bomber ? slot.Label : slot.Label.Substring(3);
    }
}
