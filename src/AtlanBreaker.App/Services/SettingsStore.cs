using System.Collections.Generic;
using AtlanBreaker.Core;

namespace AtlanBreaker.App.Services
{
    // Owns the settings dictionary (atlan-breaker.json) like CompactForm
    // did, but Save() merges into a freshly loaded file first so account
    // changes made through AtlanCore.SaveAccounts are never clobbered by
    // a stale in-memory copy.
    public class SettingsStore
    {
        Dictionary<string, object> settings;

        public SettingsStore()
        {
            settings = AtlanCore.LoadSettings();
        }

        public Dictionary<string, object> All { get { return settings; } }

        public int GetInt(string key, int def) { return AtlanCore.GetInt(settings, key, def); }

        public string GetStr(string key, string def) { return AtlanCore.GetStr(settings, key, def); }

        public void Set(string key, object value) { settings[key] = value; }

        public void Save()
        {
            Dictionary<string, object> fresh = AtlanCore.LoadSettings();
            foreach (KeyValuePair<string, object> kv in settings) fresh[kv.Key] = kv.Value;
            settings = fresh;
            AtlanCore.SaveSettings(settings);
        }
    }
}
