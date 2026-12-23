using System;
using Hkmp.Api.Server;
using Hkmp.Game.Settings;
using HKMP.Rounds.Settings;

namespace HKMP.Rounds.Server
{
    internal sealed class PvpModeServerSettings
    {
        private readonly IServerApi _serverApi;
        private DamageSnapshot _baseDamage;
        private DamageSnapshot _appliedDamage;
        private bool _originalPvpEnabled;
        private bool _originalBodyDamageEnabled;
        private bool _overrideActive;
        private bool _roundActive;
        private bool _disablePvpBeforeRound;
        private PvpMode _mode = PvpMode.Quick;
        private static PvpModeServerSettings _activeInstance;

        private struct DamageSnapshot
        {
            public byte NailDamage;
            public byte GreatSlashDamage;
            public byte DashSlashDamage;
            public byte CycloneSlashDamage;
            public byte VengefulSpiritDamage;
            public byte ShadeSoulDamage;
            public byte DesolateDiveDamage;
            public byte DescendingDarkDamage;
            public byte HowlingWraithDamage;
            public byte AbyssShriekDamage;
            public byte GrubberflyElegyDamage;
            public byte SporeShroomDamage;
            public byte SporeDungShroomDamage;
            public byte ThornOfAgonyDamage;
            public byte SharpShadowDamage;
        }

        public static bool IsActive
        {
            get { return _activeInstance != null && _activeInstance._overrideActive; }
        }

        public PvpModeServerSettings(IServerApi serverApi)
        {
            _serverApi = serverApi ?? throw new ArgumentNullException(nameof(serverApi));
            _activeInstance = this;
        }

        public bool Configure(
            PvpMode mode,
            bool roundActive,
            bool disablePvpBeforeRound,
            out string message)
        {
            if (!IsValidMode(mode))
            {
                message = "Invalid PvP mode.";
                return false;
            }

            return ChangeState(mode, roundActive, disablePvpBeforeRound, out message);
        }

        public bool SetMode(PvpMode mode, out string message)
        {
            if (!IsValidMode(mode))
            {
                message = "Invalid PvP mode.";
                return false;
            }

            return ChangeState(mode, _roundActive, _disablePvpBeforeRound, out message);
        }

        public bool SetRoundActive(bool active, out string message)
        {
            return ChangeState(_mode, active, _disablePvpBeforeRound, out message);
        }

        public bool SetDisablePvpBeforeRound(bool enabled, out string message)
        {
            return ChangeState(_mode, _roundActive, enabled, out message);
        }

        public static bool PreparePersistentServerSettings(object serverSettingsObject)
        {
            if (!IsActive || serverSettingsObject == null)
            {
                return false;
            }

            ServerSettings settings = serverSettingsObject as ServerSettings;
            if (settings == null)
            {
                return false;
            }

            try
            {
                settings.IsPvpEnabled = _activeInstance._originalPvpEnabled;
                settings.IsBodyDamageEnabled = _activeInstance._originalBodyDamageEnabled;
                ApplySnapshot(settings, _activeInstance.ResolveBaseDamage(Capture(settings)));
                return true;
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError("[HKMP.Rounds] Could not prepare the original HKMP damage settings for persistence: " + exception);
                return false;
            }
        }

        private bool ChangeState(
            PvpMode mode,
            bool roundActive,
            bool disablePvpBeforeRound,
            out string message)
        {
            PvpMode previousMode = _mode;
            bool previousRoundActive = _roundActive;
            bool previousDisablePvp = _disablePvpBeforeRound;
            bool previousOverride = _overrideActive;

            _mode = mode;
            _roundActive = roundActive;
            _disablePvpBeforeRound = disablePvpBeforeRound;

            if (ApplyCurrentState(out message))
            {
                return true;
            }

            _mode = previousMode;
            _roundActive = previousRoundActive;
            _disablePvpBeforeRound = previousDisablePvp;
            _overrideActive = previousOverride;

            string rollbackMessage;
            ApplyCurrentState(out rollbackMessage);
            return false;
        }

        private DamageSnapshot ResolveBaseDamage(DamageSnapshot live)
        {
            if (_overrideActive && (live.Equals(_appliedDamage) || live.Equals(default(DamageSnapshot))))
            {
                return _baseDamage;
            }

            return live;
        }

        private bool ApplyCurrentState(out string message)
        {
            message = string.Empty;
            ServerSettings liveSettings = GetMutableSettings(out message);
            if (liveSettings == null)
            {
                return false;
            }

            DamageSnapshot baseDamage = ResolveBaseDamage(Capture(liveSettings));
            if (!_overrideActive)
            {
                _originalPvpEnabled = liveSettings.IsPvpEnabled;
                _originalBodyDamageEnabled = liveSettings.IsBodyDamageEnabled;
            }

            ServerSettings rollbackSettings = new ServerSettings();
            rollbackSettings.SetAllProperties(liveSettings);
            ServerSettings desiredSettings = new ServerSettings();
            desiredSettings.SetAllProperties(liveSettings);
            bool blockPvp = _disablePvpBeforeRound && !_roundActive;
            desiredSettings.IsPvpEnabled = !blockPvp;
            desiredSettings.IsBodyDamageEnabled = false;
            ApplySnapshot(desiredSettings, baseDamage);

            if (!blockPvp && _mode == PvpMode.OneShot)
            {
                ApplyOneShot(desiredSettings);
            }
            else if (_roundActive && baseDamage.Equals(default(DamageSnapshot)))
            {
                ApplySnapshot(desiredSettings, Capture(new ServerSettings()));
            }

            try
            {
                _serverApi.ServerManager.ApplyServerSettings(desiredSettings);
                _baseDamage = baseDamage;
                _appliedDamage = Capture(desiredSettings);
                _overrideActive = true;
                return true;
            }
            catch (Exception exception)
            {
                message = "Could not apply PvP server settings: " + exception.Message;
                try
                {
                    _serverApi.ServerManager.ApplyServerSettings(rollbackSettings);
                }
                catch (Exception rollbackException)
                {
                    message += " Rollback failed: " + rollbackException.Message;
                }
                return false;
            }
        }


        private ServerSettings GetMutableSettings(out string message)
        {
            message = string.Empty;
            if (_serverApi == null || _serverApi.ServerManager == null)
            {
                message = "HKMP server manager is unavailable.";
                return null;
            }

            IServerSettings interfaceSettings = _serverApi.ServerManager.ServerSettings;
            ServerSettings settings = interfaceSettings as ServerSettings;
            if (settings == null)
            {
                message = "HKMP ServerSettings is not the concrete ServerSettings type.";
            }

            return settings;
        }

        private static bool IsValidMode(PvpMode mode)
        {
            return mode == PvpMode.Quick || mode == PvpMode.Long || mode == PvpMode.OneShot;
        }

        private static DamageSnapshot Capture(ServerSettings settings)
        {
            return new DamageSnapshot
            {
                NailDamage = settings.NailDamage,
                GreatSlashDamage = settings.GreatSlashDamage,
                DashSlashDamage = settings.DashSlashDamage,
                CycloneSlashDamage = settings.CycloneSlashDamage,
                VengefulSpiritDamage = settings.VengefulSpiritDamage,
                ShadeSoulDamage = settings.ShadeSoulDamage,
                DesolateDiveDamage = settings.DesolateDiveDamage,
                DescendingDarkDamage = settings.DescendingDarkDamage,
                HowlingWraithDamage = settings.HowlingWraithDamage,
                AbyssShriekDamage = settings.AbyssShriekDamage,
                GrubberflyElegyDamage = settings.GrubberflyElegyDamage,
                SporeShroomDamage = settings.SporeShroomDamage,
                SporeDungShroomDamage = settings.SporeDungShroomDamage,
                ThornOfAgonyDamage = settings.ThornOfAgonyDamage,
                SharpShadowDamage = settings.SharpShadowDamage
            };
        }

        private static void ApplySnapshot(ServerSettings settings, DamageSnapshot snapshot)
        {
            settings.NailDamage = snapshot.NailDamage;
            settings.GreatSlashDamage = snapshot.GreatSlashDamage;
            settings.DashSlashDamage = snapshot.DashSlashDamage;
            settings.CycloneSlashDamage = snapshot.CycloneSlashDamage;
            settings.VengefulSpiritDamage = snapshot.VengefulSpiritDamage;
            settings.ShadeSoulDamage = snapshot.ShadeSoulDamage;
            settings.DesolateDiveDamage = snapshot.DesolateDiveDamage;
            settings.DescendingDarkDamage = snapshot.DescendingDarkDamage;
            settings.HowlingWraithDamage = snapshot.HowlingWraithDamage;
            settings.AbyssShriekDamage = snapshot.AbyssShriekDamage;
            settings.GrubberflyElegyDamage = snapshot.GrubberflyElegyDamage;
            settings.SporeShroomDamage = snapshot.SporeShroomDamage;
            settings.SporeDungShroomDamage = snapshot.SporeDungShroomDamage;
            settings.ThornOfAgonyDamage = snapshot.ThornOfAgonyDamage;
            settings.SharpShadowDamage = snapshot.SharpShadowDamage;
        }

        private static void ApplyOneShot(ServerSettings settings)
        {
            settings.NailDamage = 0;
            settings.GreatSlashDamage = 2;
            settings.DashSlashDamage = 2;
            settings.CycloneSlashDamage = 0;
            settings.VengefulSpiritDamage = 1;
            settings.ShadeSoulDamage = 2;
            settings.DesolateDiveDamage = 1;
            settings.DescendingDarkDamage = 2;
            settings.HowlingWraithDamage = 1;
            settings.AbyssShriekDamage = 2;
            settings.GrubberflyElegyDamage = 1;
            settings.SporeShroomDamage = 0;
            settings.SporeDungShroomDamage = 0;
            settings.ThornOfAgonyDamage = 0;
            settings.SharpShadowDamage = 0;
        }

    }
}