using System;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace Japensou.NuclearOption.Superheavy
{
    internal static class SuperheavyGunship
    {
        private const string InfoPrefix = "BG280G_";
        private static readonly AccessTools.FieldRef<Turret, bool> Manual = AccessTools.FieldRefAccess<Turret, bool>("manual");
        private static readonly AccessTools.FieldRef<AimSolver, Unit> BoundTarget = AccessTools.FieldRefAccess<AimSolver, Unit>("currentTarget");
        private static ManualLogSource log;
        [ThreadStatic] private static Gun automaticGun;

        internal static void Install(Harmony harmony, ManualLogSource logger)
        {
            log = logger;
            harmony.CreateClassProcessor(typeof(RegisterMountedTurrets)).Patch();
            harmony.CreateClassProcessor(typeof(OwnAimOrigin)).Patch();
            harmony.CreateClassProcessor(typeof(AutomaticTurretScope)).Patch();
            harmony.CreateClassProcessor(typeof(AutomaticGunAuthority)).Patch();
            harmony.CreateClassProcessor(typeof(ObservedBulletOwner)).Patch();
            harmony.CreateClassProcessor(typeof(ManualNuclearBattery)).Patch();
            harmony.CreateClassProcessor(typeof(Guided155Target)).Patch();
            harmony.CreateClassProcessor(typeof(NuclearTargetSelection)).Patch();
            harmony.CreateClassProcessor(typeof(MountAmmunition)).Patch();
            NuclearShellWarheads.Install(harmony);
            log.LogInfo("BG-280 ventral batteries active: independent turret authority; tactical 155 mm manual-only, " +
                NuclearShellWarheads.ShellsPerWarhead + " nuclear 155 mm shells per warhead.");
        }

        private static bool IsBg(Aircraft owner) => owner != null && owner.definition?.jsonKey == "jp_bg280_bomber";

        [HarmonyPatch(typeof(Hardpoint), nameof(Hardpoint.SpawnMount))]
        private static class RegisterMountedTurrets
        {
            private static void Postfix(Aircraft __0, global::NuclearOption.SavedMission.Loadout.Mount __1, GameObject __result)
            {
                var railMount=__1.WeaponMount;
                if (!IsBg(__0) || __result == null || railMount?.info == null ||
                    !railMount.info.name.StartsWith(InfoPrefix, StringComparison.Ordinal)) return;
                int added = 0;
                // Native SpawnMount already registers every Gun, including its
                // ammo mass. It only attaches the first Turret. Never register a
                // Gun twice to repair that separate turret-controller omission.
                foreach (var turret in __result.GetComponentsInChildren<Turret>(false))
                {
                    var gun = turret.GetWeapon() as Gun;
                    if (gun?.info == null || !gun.info.name.StartsWith(InfoPrefix, StringComparison.Ordinal)) continue;
                    var station = __0.weaponStations.FirstOrDefault(s => s.Weapons.Contains(gun));
                    if (station == null)
                    {
                        log.LogError("BG-280 mounted gun has no native station: " + gun.name);
                        continue;
                    }
                    if (station.Turrets != null && station.Turrets.Contains(turret)) continue;
                    turret.AttachToWeaponManager(__0);
                    added++;
                }
                if (added > 0) log.LogInfo("BG-280 registered " + added + " additional native turret controller(s) for " + railMount.jsonKey + ".");
            }
        }

        private static Gun Battery(Turret turret)
        {
            if (!(turret.GetAttachedUnit() is Aircraft owner) || !IsBg(owner)) return null;
            var gun = turret.GetWeapon() as Gun;
            return gun != null && gun.info != null && gun.info.name.StartsWith(InfoPrefix, StringComparison.Ordinal) ? gun : null;
        }

        [HarmonyPatch(typeof(Turret), "FixedUpdate")]
        private static class AutomaticTurretScope
        {
            private static void Prefix(Turret __instance, bool ___manual, out Gun __state)
            {
                __state = automaticGun;
                automaticGun = ___manual ? null : Battery(__instance);
            }
            private static void Finalizer(Gun __state) => automaticGun = __state;
        }

        [HarmonyPatch(typeof(Gun), nameof(Gun.Fire), new[] { typeof(Unit), typeof(Unit), typeof(Vector3), typeof(WeaponStation), typeof(GlobalPosition) })]
        private static class AutomaticGunAuthority
        {
            private static bool Prefix(Gun __instance) => automaticGun == null || automaticGun == __instance;
        }

        [HarmonyPatch(typeof(BulletSim), nameof(BulletSim.Create))]
        private static class ObservedBulletOwner
        {
            private static void Prefix(Unit __0, Gun __1, ref Turret __2)
            {
                if (!(__0 is Aircraft owner) || !IsBg(owner) || __1?.info == null ||
                    !__1.info.name.StartsWith(InfoPrefix, StringComparison.Ordinal)) return;
                // Native Gun.SpawnBullet passes station.GetTurret() (the first
                // controller). Each pair's second gun must report trajectory
                // observations to its own native AimSolver instead.
                var own = __1.GetComponentInParent<Turret>();
                if (own != null) __2 = own;
            }
        }

        [HarmonyPatch(typeof(Turret), nameof(Turret.SetTarget))]
        private static class OwnAimOrigin
        {
            private static void Prefix(AimSolver ___aimSolver, out Unit __state) =>
                __state = ___aimSolver == null ? null : BoundTarget(___aimSolver);

            private static void Postfix(Turret __instance, AimSolver ___aimSolver, bool ___manual,
                ref float ___timeOnTarget, Unit __state)
            {
                var gun = Battery(__instance);
                if (gun == null || ___aimSolver == null)
                    return;
                Unit target = __instance.GetTarget();
                ___aimSolver.SetTarget(__instance.GetAttachedUnit(), target, gun.transform, gun.info);
                gun.SetTarget(target);
                if (!___manual && target != __state)
                {
                    ___timeOnTarget = 0f;
                    gun.Safety = true;
                }
            }
        }

        [HarmonyPatch(typeof(Turret), "AssessTargetPriority")]
        private static class NuclearTargetSelection
        {
            private static bool Prefix(Turret __instance)
            {
                var gun = Battery(__instance);
                // Keep the optional tactical shell out of autonomous datalink
                // target selection. The selected native weapon station still aims it.
                return gun == null || !gun.info.nuclear || Manual(__instance);
            }
        }

        [HarmonyPatch(typeof(Gun), nameof(Gun.Fire), new[] { typeof(Unit), typeof(Unit), typeof(Vector3), typeof(WeaponStation), typeof(GlobalPosition) })]
        private static class ManualNuclearBattery
        {
            private static bool Prefix(Gun __instance)
            {
                if (__instance.info == null || !__instance.info.nuclear ||
                    !__instance.info.name.StartsWith(InfoPrefix, StringComparison.Ordinal))
                    return true;
                var turret = __instance.GetComponentInParent<Turret>();
                return turret != null && Manual(turret);
            }
        }

        [HarmonyPatch(typeof(Gun), nameof(Gun.Fire), new[] { typeof(Unit), typeof(Unit), typeof(Vector3), typeof(WeaponStation), typeof(GlobalPosition) })]
        private static class Guided155Target
        {
            [HarmonyPriority(Priority.Last)]
            private static bool Prefix(Gun __instance, Unit __1)
            {
                if (__instance.info == null ||
                    (!__instance.info.name.StartsWith("BG280G_155", StringComparison.Ordinal) &&
                     !__instance.info.name.StartsWith("BG280G_203", StringComparison.Ordinal)))
                    return true;
                // Native WeaponManager permits gun fire with an empty target list,
                // while InertialSeekerShell dereferences its datalink target. Gun.Fire
                // itself ignores its target argument; SpawnBullet uses the separate
                // cache populated by Gun.SetTarget. Keep guided 155/203 variants on that
                // native target path, without restricting unguided 30/57 mm fire.
                if (__1 == null || __1.disabled)
                    return false;
                __instance.SetTarget(__1);
                return true;
            }
        }

        [HarmonyPatch(typeof(WeaponMount), nameof(WeaponMount.Initialize))]
        private static class MountAmmunition
        {
            private static readonly AccessTools.FieldRef<Gun, int> Capacity = AccessTools.FieldRefAccess<Gun, int>("magazineCapacity");
            private static readonly AccessTools.FieldRef<Gun, int> Reserves = AccessTools.FieldRefAccess<Gun, int>("magazines");

            private static void Postfix(WeaponMount __instance)
            {
                if (__instance.info == null || !__instance.info.name.StartsWith(InfoPrefix, StringComparison.Ordinal) || __instance.prefab == null)
                    return;
                var guns = __instance.prefab.GetComponentsInChildren<Gun>(true)
                    .Where(g => g.info != null && g.info.name.StartsWith(InfoPrefix, StringComparison.Ordinal)).Distinct().ToArray();
                if (guns.Length == 0)
                    return;
                __instance.ammo = guns.Sum(g => Capacity(g) * (1 + Reserves(g)));
                __instance.mass = __instance.emptyMass + __instance.ammo * __instance.info.massPerRound;
                __instance.mountName = __instance.info.weaponName + (guns.Length > 1 ? " x" + guns.Length : "") +
                    " (" + __instance.ammo + " rounds)";
            }
        }

        // Owner 03/12/2026: "quero q 1 ogiva equivalha a 6 tiros" for the 155 mm nuclear battery. The game counts one warhead
        // per nuclear round everywhere (measured IL): menu and AI loadout checks compare rounds with the warheads available,
        // spawn/return move GetCurrentWarheads between aircraft and airbase, and the rearmer caps rounds by the airbase's
        // warheads and removes one per round. Here 155N rounds count as warheads rounded up when taken (spawn, loadout, rearm)
        // and down when given back (return); checks that involve no other nuclear weapon see 6x the warheads available.
        internal static class NuclearShellWarheads
        {
            internal const string Info = "BG280G_155N_Info";
            internal const int ShellsPerWarhead = 6;
            private static readonly AccessTools.FieldRef<WeaponManager, Aircraft> Owner = AccessTools.FieldRefAccess<WeaponManager, Aircraft>("aircraft");
            [ThreadStatic] private static int shellChecks;
            [ThreadStatic] private static int rearming;
            [ThreadStatic] private static bool returning;

            private static bool Is155n(WeaponInfo info) => info != null && info.nuclear && info.name == Info;
            private static int Up(int shells) => (shells + ShellsPerWarhead - 1) / ShellsPerWarhead;
            private static int Scaled(int warheads) => warheads <= 0 || warheads >= int.MaxValue / ShellsPerWarhead ? warheads : warheads * ShellsPerWarhead;
            // true when there is a nuclear weapon and every nuclear weapon is the 155N
            private static bool OnlyShells(System.Collections.Generic.IEnumerable<WeaponInfo> infos)
            {
                bool any = false;
                foreach (var i in infos) { if (i == null || !i.nuclear) continue; if (i.name != Info) return false; any = true; }
                return any;
            }

            internal static void Install(Harmony harmony)
            {
                foreach (var t in new[] { typeof(CurrentWarheads), typeof(Returning), typeof(LoadoutWarheads), typeof(MountCheck), typeof(HqCheck),
                                          typeof(Rearm), typeof(AirbaseWarheads), typeof(AiWarheads), typeof(RearmRemove) })
                    harmony.CreateClassProcessor(t).Patch();
            }

            [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.GetCurrentWarheads))]
            private static class CurrentWarheads
            {
                private static void Postfix(WeaponManager __instance, ref int __result)
                {
                    var stations = Owner(__instance)?.weaponStations;
                    if (stations == null) return;
                    foreach (var s in stations)
                        if (s != null && Is155n(s.WeaponInfo) && s.Ammo > 0)
                            __result += (returning ? s.Ammo / ShellsPerWarhead : Up(s.Ammo)) - s.Ammo;
                }
            }

            [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.ReturnWeapons))]
            private static class Returning
            {
                private static void Prefix() => returning = true;
                private static void Finalizer() => returning = false;
            }

            [HarmonyPatch(typeof(WeaponChecker), nameof(WeaponChecker.GetLoadoutFullWarheads))]
            private static class LoadoutWarheads
            {
                private static void Postfix(WeaponManager __0, ref int __result)
                {
                    var weapons = __0?.GetCurrentLoadout()?.CourierWeapons();
                    if (weapons == null || __0.hardpointSets == null) return;
                    for (int i = 0; i < weapons.Count && i < __0.hardpointSets.Length; i++)
                    {
                        var m = weapons[i];
                        if (m == null || !Is155n(m.info)) continue;
                        int shells = __0.hardpointSets[i].hardpoints.Count * m.ammo;
                        __result += Up(shells) - shells;
                    }
                }
            }

            [HarmonyPatch(typeof(WeaponChecker), nameof(WeaponChecker.MountAllowedNuclear))]
            private static class MountCheck
            {
                private static void Prefix(WeaponMount __0, out bool __state) { __state = __0 != null && Is155n(__0.info); if (__state) shellChecks++; }
                private static void Finalizer(bool __state) { if (__state) shellChecks--; }
            }

            [HarmonyPatch(typeof(global::NuclearOption.SavedMission.Loadout), nameof(global::NuclearOption.SavedMission.Loadout.AllowedByHQ))]
            private static class HqCheck
            {
                private static void Prefix(global::NuclearOption.SavedMission.Loadout __instance, out bool __state)
                {
                    __state = __instance?.CourierWeapons() != null && OnlyShells(__instance.CourierWeapons().Where(m => m != null).Select(m => m.info));
                    if (__state) shellChecks++;
                }
                private static void Finalizer(bool __state) { if (__state) shellChecks--; }
            }

            [HarmonyPatch(typeof(Rearmer), nameof(Rearmer.ProcessRearmRequest))]
            private static class Rearm
            {
                private static void Prefix(Unit __0, out bool __state)
                {
                    __state = __0?.weaponStations != null && OnlyShells(__0.weaponStations.Where(s => s != null).Select(s => s.WeaponInfo));
                    if (__state) { shellChecks++; rearming++; }
                }
                private static void Finalizer(bool __state) { if (__state) { shellChecks--; rearming--; } }
            }

            [HarmonyPatch(typeof(Airbase), nameof(Airbase.GetWarheads))]
            private static class AirbaseWarheads
            {
                private static void Postfix(ref int __result) { if (shellChecks > 0) __result = Scaled(__result); }
            }

            [HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.GetWarheadAvailableForAI))]
            private static class AiWarheads
            {
                private static void Postfix(ref int __result) { if (shellChecks > 0) __result = Scaled(__result); }
            }

            // the rearmer removes one warhead per round loaded; here one per 6 shells (rounded up)
            [HarmonyPatch(typeof(Airbase), nameof(Airbase.RemoveWarheads))]
            private static class RearmRemove
            {
                private static void Prefix(ref int __0) { if (rearming > 0 && __0 > 0) __0 = Up(__0); }
            }
        }
    }
}
