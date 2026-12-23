using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HKMP.Rounds.Client;

using GlobalEnums;
using Modding;
using MonoMod.RuntimeDetour;
using UnityEngine;

namespace HKMP.Rounds.Client.Combat
{
    internal static class LastAttackerTracker
    {
        private static bool _initialized;

        private static ushort? _lastAttackerId;

        private static float _lastAttackTime =
            -Mathf.Infinity;

        private const float LastAttackFallbackWindow =
            2.0f;

        private static ushort? _playingAttacker;
        private static readonly Dictionary<GameObject, ushort> _attackOwners =
            new Dictionary<GameObject, ushort>();
        private static readonly List<GameObject> _expiredAttacks = new List<GameObject>();

        private static readonly List<Hook>
            _hkmpHooks =
                new List<Hook>();

        private static readonly string[]
            _hkmpAttackTypes =
            {
                "Hkmp.Animation.Effects.VengefulSpirit",
                "Hkmp.Animation.Effects.ShadeSoul",
                "Hkmp.Animation.Effects.Slash",
                "Hkmp.Animation.Effects.AltSlash",
                "Hkmp.Animation.Effects.DownSlash",
                "Hkmp.Animation.Effects.UpSlash",
                "Hkmp.Animation.Effects.WallSlash"
            };



        public static void Initialize()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;

            _lastAttackerId = null;

            _lastAttackTime =
                -Mathf.Infinity;

            _attackOwners.Clear();
            _expiredAttacks.Clear();

            On.HeroController.TakeDamage +=
                OnHeroTakeDamage;

            On.DamageHero.OnEnable += OnDamageHeroEnabled;
            InstallHkmpAttackHooks();
        }

        private static void InstallHkmpAttackHooks()
        {
            Assembly hkmpAssembly =
                FindHkmpAssembly();

            if (hkmpAssembly == null)
            {
                Modding.Logger.LogError(
                    "[HKMP.Rounds] HKMP assembly could not be resolved through ModHooks.GetMod(\"HKMP\").");

                return;
            }

            HashSet<string> hookedTypes = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < _hkmpAttackTypes.Length; i++)
            {
                hookedTypes.Add(_hkmpAttackTypes[i]);
                InstallHkmpPlayHook(hkmpAssembly, _hkmpAttackTypes[i]);
            }

            try
            {
                Type[] allTypes = hkmpAssembly.GetTypes();
                for (int i = 0; i < allTypes.Length; i++)
                {
                    Type type = allTypes[i];
                    if (type == null || type.IsAbstract || type.IsInterface)
                    {
                        continue;
                    }

                    string fullName = type.FullName ?? string.Empty;
                    if (!fullName.StartsWith("Hkmp.Animation.Effects.", StringComparison.Ordinal) ||
                        !hookedTypes.Add(fullName))
                    {
                        continue;
                    }

                    InstallHkmpPlayHook(hkmpAssembly, fullName);
                }
            }
            catch
            {
            }
        }

        private static Assembly FindHkmpAssembly()
        {
            try
            {
                Mod hkmpMod =
                    (Mod)ModHooks.GetMod(
                        "HKMP");

                if (hkmpMod == null)
                {
                    return null;
                }

                Type hkmpType =
                    hkmpMod.GetType();

                if (hkmpType == null)
                {
                    return null;
                }

                return hkmpType.Assembly;
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Rounds] Failed to resolve HKMP assembly through ModHooks. " +
                    "Exception=" +
                    exception);

                return null;
            }
        }


        private static void InstallHkmpPlayHook(
            Assembly hkmpAssembly,
            string typeName)
        {
            Type effectType =
                hkmpAssembly.GetType(
                    typeName,
                    false);

            if (effectType == null)
            {
                return;
            }

            MethodInfo playMethod =
                effectType.GetMethod(
                    "Play",
                    BindingFlags.Instance |
                    BindingFlags.Public |
                    BindingFlags.NonPublic,
                    null,
                    new Type[]
                    {
                        typeof(GameObject),
                        typeof(bool[])
                    },
                    null);

            if (playMethod == null ||
                playMethod.ReturnType != typeof(void))
            {
                return;
            }

            try
            {
                Type selfType =
                    effectType;

                Type origDelegateType =
                    Expression.GetDelegateType(
                        selfType,
                        typeof(GameObject),
                        typeof(bool[]),
                        typeof(void));

                Type hookDelegateType =
                    Expression.GetDelegateType(
                        origDelegateType,
                        selfType,
                        typeof(GameObject),
                        typeof(bool[]),
                        typeof(void));

                MethodInfo genericHookMethod =
                    typeof(LastAttackerTracker).GetMethod(
                        "OnHkmpPlayGeneric",
                        BindingFlags.Static |
                        BindingFlags.NonPublic);

                if (genericHookMethod == null)
                {
                    return;
                }

                MethodInfo closedHookMethod =
                    genericHookMethod.MakeGenericMethod(
                        selfType);

                Delegate hookDelegate =
                    Delegate.CreateDelegate(
                        hookDelegateType,
                        closedHookMethod);

                Hook hook =
                    new Hook(
                        playMethod,
                        hookDelegate);

                _hkmpHooks.Add(
                    hook);
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Rounds] Failed to install HKMP Play hook: " +
                    typeName +
                    " Exception=" +
                    exception);
            }
        }

        private static void OnHkmpPlayGeneric<TSelf>(
            Action<TSelf, GameObject, bool[]> orig,
            TSelf self,
            GameObject playerObject,
            bool[] effectInfo)
        {
            bool resolved = TryGetPlayerIdFromObject(playerObject, out ushort attackerId);
            if (resolved && !PvpModeClientController.IsAttackerAllowed(attackerId))
            {
                return;
            }

            if (resolved && RoundClientManager.IsRoundActive)
            {
                _lastAttackerId = attackerId;
                _lastAttackTime = Time.time;
            }

            ushort? previous = _playingAttacker;
            _playingAttacker = resolved ? attackerId : (ushort?)null;
            try
            {
                orig(self, playerObject, effectInfo);
            }
            finally
            {
                _playingAttacker = previous;
            }
        }

        private static void OnDamageHeroEnabled(On.DamageHero.orig_OnEnable orig, DamageHero self)
        {
            orig(self);
            if (_playingAttacker.HasValue)
            {
                _attackOwners[self.gameObject] = _playingAttacker.Value;
            }
            else if (_attackOwners.Count != 0)
            {
                _attackOwners.Remove(self.gameObject);
            }
        }

        private static void OnHeroTakeDamage(
            On.HeroController.orig_TakeDamage orig,
            HeroController self,
            GameObject go,
            CollisionSide damageSide,
            int damageAmount,
            int hazardType)
        {
            ushort attackerId;

            bool attackerFound =
                TryResolveAttacker(
                    go,
                    out attackerId);

            if (attackerFound)
            {
                if (!PvpModeClientController.IsAttackerAllowed(attackerId))
                {
                    return;
                }

                _lastAttackerId = attackerId;
                _lastAttackTime = Time.time;
            }
            else if (
                RoundClientManager.IsRoundActive &&
                HasDamageHeroInHierarchy(go) &&
                TryGetRecentAttacker(out attackerId))
            {
                attackerFound = true;
            }

            orig(
                self,
                go,
                damageSide,
                damageAmount,
                hazardType);

            if (!attackerFound ||
                !RoundClientManager.IsRoundActive ||
                self == null ||
                HeroController.instance == null ||
                self != HeroController.instance ||
                self.playerData == null)
            {
                return;
            }

            int health =
                self.playerData.GetInt(
                    "health");

            if (health > 0)
            {
                return;
            }

            ClientDeathTracker.ReportPvpDeath(
                attackerId);
        }

        private static bool TryResolveAttacker(
            GameObject source,
            out ushort attackerId)
        {
            attackerId = 0;

            if (source == null)
            {
                return false;
            }

            Transform current =
                source.transform;

            while (current != null)
            {
                if (_attackOwners.TryGetValue(current.gameObject, out attackerId))
                {
                    return true;
                }

                if (TryParsePlayerContainer(
                    current.name,
                    out attackerId))
                {
                    return true;
                }

                current =
                    current.parent;
            }

            return false;
        }

        private static bool HasDamageHeroInHierarchy(
            GameObject source)
        {
            if (source == null)
            {
                return false;
            }

            Transform current =
                source.transform;

            while (current != null)
            {
                if (current.GetComponent<DamageHero>() != null)
                {
                    return true;
                }

                current =
                    current.parent;
            }

            return false;
        }

        internal static bool TryGetRecentAttacker(
            out ushort playerId)
        {
            playerId = 0;

            if (!_lastAttackerId.HasValue ||
                !PvpModeClientController.IsAttackerAllowed(_lastAttackerId.Value) ||
                !RoundClientManager.IsRoundActive ||
                float.IsNegativeInfinity(_lastAttackTime))
            {
                return false;
            }

            float age =
                Time.time -
                _lastAttackTime;

            if (age < 0f ||
                age > LastAttackFallbackWindow)
            {
                return false;
            }

            playerId =
                _lastAttackerId.Value;

            return true;
        }

        private static bool TryGetPlayerIdFromObject(
            GameObject playerObject,
            out ushort playerId)
        {
            playerId = 0;

            if (playerObject == null)
            {
                return false;
            }

            Transform current =
                playerObject.transform;

            while (current != null)
            {
                if (TryParsePlayerContainer(
                    current.name,
                    out playerId))
                {
                    return true;
                }

                current =
                    current.parent;
            }

            return false;
        }

        private static bool TryParsePlayerContainer(
            string objectName,
            out ushort playerId)
        {
            playerId = 0;

            if (string.IsNullOrEmpty(objectName))
            {
                return false;
            }

            const string prefix =
                "Player Container ";

            if (!objectName.StartsWith(
                prefix,
                StringComparison.Ordinal))
            {
                return false;
            }

            string idText =
                objectName.Substring(
                    prefix.Length);

            ushort parsedId;

            if (!ushort.TryParse(
                idText,
                out parsedId))
            {
                return false;
            }

            playerId =
                parsedId;

            return true;
        }


        public static void FilterSpawnedAttacks(bool inMantis)
        {
            if (_attackOwners.Count == 0)
            {
                return;
            }

            foreach (KeyValuePair<GameObject, ushort> pair in _attackOwners)
            {
                if (pair.Key == null || !pair.Key.activeInHierarchy ||
                    (inMantis && !PhantomMapClientController.MatchesMantisInstance(pair.Value)))
                {
                    _expiredAttacks.Add(pair.Key);
                }
            }

            for (int i = 0; i < _expiredAttacks.Count; i++)
            {
                GameObject attack = _expiredAttacks[i];
                _attackOwners.Remove(attack);
                if (attack == null || !attack.activeInHierarchy)
                {
                    continue;
                }

                foreach (ParticleSystem particle in attack.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (particle != null)
                    {
                        particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    }
                }
                attack.SetActive(false);
            }
            _expiredAttacks.Clear();
        }

        public static void Clear()
        {
            _lastAttackerId = null;
            _lastAttackTime = -Mathf.Infinity;
            _attackOwners.Clear();
            _expiredAttacks.Clear();
        }
    }
}
