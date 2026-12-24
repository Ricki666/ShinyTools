// ============================================================================
//  ShinyTools for Crab Game                                   by Ricki666
//  https://github.com/Ricki666/ShinyTools
//
//  A better inventory for Crab Game (BepInEx 6 IL2CPP, build be.577):
//   - Inventory browser with search, filters, sorting and big item details
//   - Trade value estimates (rules you can edit) instead of Steam's 0.03 floor
//   - Try items on, save full outfits and switch outfits from any lobby (F7)
//   - Drip Inspector: what every player in the lobby wears and what it is worth (F8)
//   - Crate and collection stats
//   - Built-in fix for shiny values on PCs that use a comma for decimals
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.IL2CPP;
using BepInEx.Logging;
using HarmonyLib;
using UnhollowerRuntimeLib;
using UnityEngine;

using CosmeticsMgr = MonoBehaviourPublicLi1CoalDi2InitCoUIUnique;
using InvMgr = MonoBehaviourPublicStCaSt1ObSthaUIStmaUnique;
using InvItem = MonoBehaviourPublicStCaSt1ObSthaUIStmaUnique.ObjectNPublicIComparableStDi2InStStUnique;
using InvUI = MonoBehaviourPublicGaitTrcoObplmeObTenIUnique;
using ItemSlot = MonoBehaviourPublicIPointerEnterHandlerIEventSystemHandlerIPointerExitHandlerRaicbgRashovTeRaitquUnique;
using Tooltip = MonoBehaviourPublicRebaTrliTeTrlinataTeUnique;
using CrateOpener = MonoBehaviourPublicGacrgrGaTrhiObsfSkreUnique;
using PlayerCos = MonoBehaviourPublicSkhafaSkshtobaSkMeMaUnique;
using PlayerWindow = MonoBehaviourPublicTrwiReGakibaGaTeplmuUnique;
using PlayerList = MonoBehaviourPublicGapaTrconaGaDi2UIObUnique;
using SteamMgr = MonoBehaviourPublicObInUIgaStCSBoStcuCSUnique;
using ItemUtils = MonoBehaviourPublicStStStStStStStStStStUnique;
using ItemType = CosmeticItem.EnumNPublicSealedvaNoHaFaHaShOtBoToBaUnique;
using Props = Il2CppSystem.Collections.Generic.Dictionary<string, string>;

namespace ShinyTools
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "ricki666.shinytools";
        public const string Name = "ShinyTools";
        public const string Version = "1.1.0";
        public const string Author = "Ricki666";

        internal static ManualLogSource L;
        internal static string DataDir;

        internal static ConfigEntry<KeyCode> PanelKey, PreviewKey, ResetKey, OutfitKey, DripKey;
        internal static ConfigEntry<bool> PricesEnabled, FixDecimals;
        internal static ConfigEntry<int> Currency, PriceCacheHours;

        public override void Load()
        {
            L = Log;
            DataDir = Path.Combine(Paths.ConfigPath, "ShinyTools");
            Directory.CreateDirectory(DataDir);

            PanelKey = Config.Bind("Keys", "InventoryKey", KeyCode.F6, "Open ShinyTools while the inventory is open");
            OutfitKey = Config.Bind("Keys", "OutfitMenuKey", KeyCode.F7, "Quick outfit menu (menu and lobbies)");
            DripKey = Config.Bind("Keys", "DripInspectorKey", KeyCode.F8, "See what everyone in the lobby is wearing and what it is worth");
            PreviewKey = Config.Bind("Keys", "TryOnKey", KeyCode.P, "Try on the hovered / selected item");
            ResetKey = Config.Bind("Keys", "ResetPreviewKey", KeyCode.R, "Go back to your equipped outfit");
            PricesEnabled = Config.Bind("Market", "ShowSteamListings", true, "Look up the Steam Market listing of the selected item");
            Currency = Config.Bind("Market", "Currency", 3, "Steam currency id (1 = USD, 2 = GBP, 3 = EUR)");
            PriceCacheHours = Config.Bind("Market", "CacheHours", 24, "How long a Steam listing is remembered");
            FixDecimals = Config.Bind("General", "FixDecimalSeparator", true, "Fix shiny values (500% instead of 60%) on PCs that use a comma for decimals");

            if (FixDecimals.Value) DecimalFix.Apply();
            Prices.Init();
            CrateStats.Load();
            Filters.Load();
            Outfits.Load();
            Values.Load();

            ClassInjector.RegisterTypeInIl2Cpp<ShinyBehaviour>();
            AddComponent<ShinyBehaviour>();
            ClassInjector.RegisterTypeInIl2Cpp<DripBehaviour>();
            AddComponent<DripBehaviour>();
            new Harmony(Guid).PatchAll(typeof(Patches));
            try { new Harmony(Guid + ".drip").PatchAll(typeof(DripPatches)); }
            catch (Exception e) { Log.LogWarning("player list click not available: " + e.Message); }

            Log.LogInfo("ShinyTools " + Version + " by " + Author + " - inventory: " + PanelKey.Value + ", outfits: " + OutfitKey.Value + ", drip: " + DripKey.Value);
        }
    }

    // ------------------------------------------------------------------ decimal fix (was ShinyFix)
    internal static class DecimalFix
    {
        public static void Apply()
        {
            try
            {
                var inv = Il2CppSystem.Globalization.CultureInfo.InvariantCulture;
                Patch(Il2CppSystem.Globalization.CultureInfo.CurrentCulture?.NumberFormat);
                Patch(Il2CppSystem.Globalization.CultureInfo.UserDefaultCulture?.NumberFormat);
                Patch(Il2CppSystem.Globalization.NumberFormatInfo.CurrentInfo);
                Il2CppSystem.Globalization.CultureInfo.s_DefaultThreadCurrentCulture = inv;
                Il2CppSystem.Globalization.CultureInfo.default_current_culture = inv;
                try { Il2CppSystem.Threading.Thread.m_CurrentCulture = inv; } catch { }
                System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
                System.Threading.Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            }
            catch (Exception e) { Plugin.L.LogWarning("decimal fix: " + e.Message); }
        }

        static void Patch(Il2CppSystem.Globalization.NumberFormatInfo n)
        {
            if (n == null) return;
            n.isReadOnly = false;
            n.numberDecimalSeparator = "."; n.numberGroupSeparator = ",";
            n.currencyDecimalSeparator = "."; n.currencyGroupSeparator = ",";
            n.percentDecimalSeparator = "."; n.percentGroupSeparator = ",";
        }
    }

    // ------------------------------------------------------------------ item helpers
    internal static class Items
    {
        public static readonly string[] RarityNames = { "Common", "Uncommon", "Rare", "Extraordinary", "Legendary", "Original", "Unique" };
        static readonly string[] rarityHex = { "#EAEAEA", "#52ADFF", "#FF3D39", "#FF62D1", "#FFEB39", "#FF9A3C", "#5CE6B8" };

        static readonly Dictionary<string, int> colorRarityCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Color> colorCache = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);

        public static string Get(Props p, string key)
        {
            if (p == null) return null;
            try
            {
                var e = p.GetEnumerator();
                while (e.MoveNext())
                    if (string.Equals(e.Current.Key, key, StringComparison.OrdinalIgnoreCase)) return e.Current.Value;
            }
            catch { }
            return null;
        }

        /// Shiny as stored by the game (0.4 - 1.0), or -1.
        public static float Shiny(Props p)
        {
            var s = Get(p, "shiny");
            if (string.IsNullOrEmpty(s)) return -1f;
            if (!float.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return -1f;
            return v > 1.5f ? v / 100f : v;
        }

        public static string Color(Props p) => Get(p, "color");
        public static string Brand(Props p) => Get(p, "brand");

        public static string Title(string s) =>
            string.IsNullOrEmpty(s) ? s : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.ToLowerInvariant());

        public static string RarityColor(int r) => rarityHex[Math.Max(0, Math.Min(6, r))];
        public static int RarityIndex(CosmeticItem i) { try { return (int)i.rarity; } catch { return 0; } }

        /// Rarity of the color itself, asked to the game. -1 if unknown.
        public static int ColorRarity(Props p) => ColorRarityOf(Color(p));

        public static int ColorRarityOf(string color)
        {
            if (string.IsNullOrEmpty(color)) return -1;
            if (colorRarityCache.TryGetValue(color, out var r)) return r;
            r = -1;
            try
            {
                var name = ItemUtils.HairColorToRarity(color);
                r = Array.FindIndex(RarityNames, n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
            }
            catch { }
            colorRarityCache[color] = r;
            return r;
        }

        /// The real in-game color for a color name.
        public static Color? GameColor(string color)
        {
            if (string.IsNullOrEmpty(color)) return null;
            if (colorCache.TryGetValue(color, out var c)) return c;
            try { c = ItemUtils.GetHairColor(color); c.a = 1f; colorCache[color] = c; return c; }
            catch { return null; }
        }

        /// Steam Market name, e.g. "Balaclava (Light Blue)" or "Shiny0.6 Balaclava (Light Blue)".
        public static string MarketName(CosmeticItem item, Props p)
        {
            if (item == null) return null;
            var shiny = Shiny(p);
            var b = BaseMarketName(item, p);
            return shiny > 0 ? "Shiny" + shiny.ToString("0.0", CultureInfo.InvariantCulture) + " " + b : b;
        }

        public static string BaseMarketName(CosmeticItem item, Props p)
        {
            if (item == null) return null;
            var color = Color(p);
            return string.IsNullOrEmpty(color) ? item.name : item.name + " (" + Title(color) + ")";
        }

        public static CosmeticItem Def(InvItem it)
        {
            try
            {
                int def = it.field_Public_SteamItemDetails_t_0.m_iDefinition.m_SteamItemDef;
                var map = CosmeticsMgr.itemIdToItem;
                if (map != null && map.ContainsKey(def)) return map[def];
            }
            catch { }
            return null;
        }

        public static IEnumerable<InvItem> All()
        {
            var d = InvMgr.inventoryItems;
            if (d == null) yield break;
            var e = d.GetEnumerator();
            while (e.MoveNext()) yield return e.Current.Value;
        }
    }

    // ------------------------------------------------------------------ Steam HTTP (Unity's web stack is stripped in this game)
    internal class SteamGet
    {
        SteamworksNative.HTTPRequestHandle h;
        SteamworksNative.SteamAPICall_t call;
        readonly float started;

        public SteamGet(string url)
        {
            started = Time.unscaledTime;
            h = SteamworksNative.SteamHTTP.CreateHTTPRequest(SteamworksNative.EHTTPMethod.k_EHTTPMethodGET, url);
            if (!SteamworksNative.SteamHTTP.SendHTTPRequest(h, out call)) throw new Exception("SendHTTPRequest failed");
        }

        /// null while running, "" on failure, the body when done.
        public string Poll()
        {
            if (!SteamworksNative.SteamUtils.IsAPICallCompleted(call, out bool failed))
                return Time.unscaledTime - started > 25f ? Finish(false) : null;
            return Finish(!failed);
        }

        string Finish(bool ok)
        {
            string body = "";
            try
            {
                if (ok && SteamworksNative.SteamHTTP.GetHTTPResponseBodySize(h, out uint size) && size > 0)
                {
                    var buf = new UnhollowerBaseLib.Il2CppStructArray<byte>(size);
                    if (SteamworksNative.SteamHTTP.GetHTTPResponseBodyData(h, buf, size))
                    {
                        var bytes = new byte[size];
                        for (int i = 0; i < size; i++) bytes[i] = buf[i];
                        body = Encoding.UTF8.GetString(bytes);
                    }
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("http: " + e.Message); }
            try { SteamworksNative.SteamHTTP.ReleaseHTTPRequest(h); } catch { }
            return body;
        }
    }

    /// Steam Market listings, only fetched for the item you look at (one request every few seconds).
    internal static class Prices
    {
        class Quote { public string Low, Extra; public double Value; public long Time; }

        static readonly Dictionary<string, Quote> quotes = new Dictionary<string, Quote>(StringComparer.OrdinalIgnoreCase);
        static readonly LinkedList<string> queue = new LinkedList<string>();
        static string file, activeName;
        static SteamGet active;
        static float nextRequest;
        static int backoff;
        static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        public static void Init()
        {
            file = Path.Combine(Plugin.DataDir, "market_quotes.txt");
            try
            {
                if (!File.Exists(file)) return;
                foreach (var line in File.ReadAllLines(file))
                {
                    var p = line.Split('\t');
                    if (p.Length < 5) continue;
                    quotes[p[0]] = new Quote
                    {
                        Low = p[1],
                        Value = double.Parse(p[2], CultureInfo.InvariantCulture),
                        Time = long.Parse(p[4], CultureInfo.InvariantCulture),
                        Extra = p.Length > 5 ? p[5] : ""
                    };
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("quotes: " + e.Message); }
        }

        static void Save()
        {
            try
            {
                File.WriteAllLines(file, quotes.Select(kv => kv.Key + "\t" + kv.Value.Low + "\t" +
                    kv.Value.Value.ToString(CultureInfo.InvariantCulture) + "\t0\t" + kv.Value.Time + "\t" + kv.Value.Extra));
            }
            catch { }
        }

        /// "0,03€ (12 listed)" style text, "no listings", or null while unknown. Queues a lookup.
        public static string Listing(string name)
        {
            if (string.IsNullOrEmpty(name) || !Plugin.PricesEnabled.Value) return null;
            if (quotes.TryGetValue(name, out var q))
            {
                if (Now - q.Time > Plugin.PriceCacheHours.Value * 3600L) Request(name);
                return q.Value >= 0 ? q.Low + (q.Extra.Length > 0 ? "   " + q.Extra : "") : "no listings";
            }
            Request(name);
            return null;
        }

        public static double ValueOrNeg(string name) =>
            name != null && quotes.TryGetValue(name, out var q) ? q.Value : -1;

        static void Request(string name)
        {
            if (queue.Contains(name)) return;
            queue.AddFirst(name);
            while (queue.Count > 8) queue.RemoveLast();
        }

        public static void Pump()
        {
            if (!Plugin.PricesEnabled.Value) return;
            float t = Time.unscaledTime;
            if (active != null)
            {
                string body;
                try { body = active.Poll(); } catch { body = ""; }
                if (body == null) return;
                active = null;
                if (!body.Contains("\"success\":true"))
                {
                    backoff = Math.Min(backoff == 0 ? 20 : backoff * 2, 300);
                    nextRequest = t + backoff;
                    return;
                }
                backoff = 0;
                string F(string k) { var m = Regex.Match(body, "\"" + k + "\":\"([^\"]*)\""); return m.Success ? Regex.Unescape(m.Groups[1].Value) : null; }
                var low = F("lowest_price"); var med = F("median_price"); var vol = F("volume");
                var extra = (med != null ? "median " + med : "") + (vol != null ? (med != null ? ", " : "") + vol + " sold/24h" : "");
                quotes[activeName] = new Quote { Low = low ?? "-", Value = Money(low), Time = Now, Extra = extra };
                Save();
                nextRequest = t + 3.5f;
                return;
            }
            if (t < nextRequest || queue.Count == 0) return;
            activeName = queue.First.Value; queue.RemoveFirst();
            try
            {
                active = new SteamGet("https://steamcommunity.com/market/priceoverview/?appid=1782210&currency=" +
                                      Plugin.Currency.Value + "&market_hash_name=" + Uri.EscapeDataString(activeName));
            }
            catch { active = null; nextRequest = t + 15; }
        }

        static double Money(string s)
        {
            if (string.IsNullOrEmpty(s)) return -1;
            var digits = new string(s.Where(c => char.IsDigit(c) || c == ',' || c == '.').ToArray());
            if (digits.Length == 0) return -1;
            int last = Math.Max(digits.LastIndexOf(','), digits.LastIndexOf('.'));
            string norm = last < 0 ? digits : digits.Substring(0, last).Replace(",", "").Replace(".", "") + "." + digits.Substring(last + 1);
            return double.TryParse(norm, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : -1;
        }
    }

    // ------------------------------------------------------------------ value estimation (community prices, not Steam's 0.03)
    internal class Estimate
    {
        public double Lo, Hi;
        public bool Manual;
        public readonly List<string> Why = new List<string>();
        public double Mid => (Lo + Hi) / 2;
        public string Text => Lo <= 0 && Hi <= 0 ? "-" : Math.Abs(Hi - Lo) < 0.005 ? Money(Lo) : Money(Lo) + " - " + Money(Hi);
        public static string Money(double v) => v >= 100 ? v.ToString("0", CultureInfo.InvariantCulture) + "€"
                                             : v >= 10 ? v.ToString("0", CultureInfo.InvariantCulture) + "€"
                                             : v.ToString("0.00", CultureInfo.InvariantCulture) + "€";
    }

    internal static class Values
    {
        // ---- rules (all editable in BepInEx/config/ShinyTools/value_rules.txt)
        static readonly double[] baseLo = new double[7], baseHi = new double[7];
        static readonly double[] shinyLo = new double[7], shinyHi = new double[7];
        static readonly Dictionary<string, double> colorMult = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, (double lo, double hi)> fixedPrices = new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase);
        public static readonly HashSet<string> Holiday = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static double holidayLo = 80, holidayHi = 400, goldenHairLo = 60, goldenHairHi = 150, shinyTopBonus = 2.0;
        static double colorRarityBonus = 0.3;
        static readonly Dictionary<string, (double lo, double hi)> userPrices = new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase);
        static string rulesFile, userFile;
        public static int Version;

        const string Defaults = @"# ShinyTools value rules - all prices in EUR, written as  low-high  or a single number.
# These are trade values (what people really pay), not Steam's lowest listing.
# Edit this file and press 'Reload rules' in the Stats tab. Your own per-item prices
# (set in game with 'Set price') live in my_prices.txt and always win over these rules.

[base]
# normal items (no shiny), by item rarity
Common = 0.03
Uncommon = 0.05
Rare = 0.10
Extraordinary = 0.30-0.60
Legendary = 2-5
Original = 5-15
Unique = 1-3

[shiny]
# value of a 0.4 shiny by item rarity. Higher shiny scales up to x(shiny_top_bonus) at 1.0
Common = 3-6
Uncommon = 5-10
Rare = 10-20
Extraordinary = 25-50
Legendary = 100-150
Original = 100-200
Unique = 2-5
shiny_top_bonus = 2.0

[colors]
# multipliers on top of the value above
pink = 2.0
black = 2.0
golden = 4.0
color_rarity_bonus = 0.3   # +30% per color rarity step (Uncommon, Rare...)

[holiday]
# Christmas 2021 shinies. Cheapest ~80, best ~400
min = 80
max = 400
# exact list from the game's Christmas Box (Party Hat is NOT holiday)
items = Santa's Beard, Santa's Hat, Elf Shoes, Messy, Scarf, Rudolph, Christmas Socks, Lucky Boots, Pumpkin, Protagonist, Gingerbread Mask, Lucky Hat, Elf Hat

[special]
golden_hair = 60-150

[fixed]
# exact items. Format:  Name = price   |  Name (Color) = price   |  add 'shiny' to only match shinies
Golden Fedora = 300-450
Elf Shoes shiny = 170-200
Brick (Creme) shiny = 200
Party Hat shiny = 4-10
Party Hat = 0.5-2
";

        public static void Load()
        {
            rulesFile = Path.Combine(Plugin.DataDir, "value_rules.txt");
            userFile = Path.Combine(Plugin.DataDir, "my_prices.txt");
            if (!File.Exists(rulesFile)) File.WriteAllText(rulesFile, Defaults);
            Parse(File.ReadAllLines(rulesFile));
            userPrices.Clear();
            try
            {
                if (File.Exists(userFile))
                    foreach (var line in File.ReadAllLines(userFile))
                    {
                        int i = line.LastIndexOf('=');
                        if (i <= 0) continue;
                        if (Range(line.Substring(i + 1), out var lo, out var hi)) userPrices[line.Substring(0, i).Trim()] = (lo, hi);
                    }
            }
            catch (Exception e) { Plugin.L.LogWarning("my_prices: " + e.Message); }
            Version++;
            Plugin.L.LogInfo("Value rules loaded: " + fixedPrices.Count + " fixed, " + Holiday.Count + " holiday items, " + userPrices.Count + " of your prices");
        }

        static bool Range(string s, out double lo, out double hi)
        {
            lo = hi = 0;
            s = s.Split('#')[0].Replace("€", "").Replace("$", "").Replace(',', '.').Trim();
            var p = s.Split('-');
            if (!double.TryParse(p[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out lo)) return false;
            hi = lo;
            if (p.Length > 1 && !double.TryParse(p[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out hi)) hi = lo;
            if (hi < lo) { var t = lo; lo = hi; hi = t; }
            return true;
        }

        static void Parse(string[] lines)
        {
            fixedPrices.Clear(); colorMult.Clear(); Holiday.Clear();
            string sec = "";
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line.StartsWith("[")) { sec = line.Trim('[', ']').ToLowerInvariant(); continue; }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Split('#')[0].Trim();
                int ri = Array.FindIndex(Items.RarityNames, n => n.Equals(k, StringComparison.OrdinalIgnoreCase));
                Range(v, out var lo, out var hi);
                switch (sec)
                {
                    case "base": if (ri >= 0) { baseLo[ri] = lo; baseHi[ri] = hi; } break;
                    case "shiny":
                        if (ri >= 0) { shinyLo[ri] = lo; shinyHi[ri] = hi; }
                        else if (k.Equals("shiny_top_bonus", StringComparison.OrdinalIgnoreCase)) shinyTopBonus = lo;
                        break;
                    case "colors":
                        if (k.Equals("color_rarity_bonus", StringComparison.OrdinalIgnoreCase)) colorRarityBonus = lo;
                        else colorMult[k] = lo;
                        break;
                    case "holiday":
                        if (k.Equals("min", StringComparison.OrdinalIgnoreCase)) holidayLo = lo;
                        else if (k.Equals("max", StringComparison.OrdinalIgnoreCase)) holidayHi = lo;
                        else if (k.Equals("items", StringComparison.OrdinalIgnoreCase))
                            foreach (var n in v.Split(',')) if (n.Trim().Length > 0) Holiday.Add(n.Trim());
                        break;
                    case "special":
                        if (k.Equals("golden_hair", StringComparison.OrdinalIgnoreCase)) { goldenHairLo = lo; goldenHairHi = hi; }
                        break;
                    case "fixed": fixedPrices[k] = (lo, hi); break;
                }
            }
        }

        /// Key used for your own prices: "Name (Color)" plus " shiny 0.8" for shinies.
        public static string UserKey(Entry e) => (e.BaseMarket ?? e.Name) + (e.Shiny > 0 ? " shiny " + Model.Shiny(e.Shiny) : "");

        public static void SetUserPrice(Entry e, double lo, double hi)
        {
            var key = UserKey(e);
            if (lo <= 0 && hi <= 0) userPrices.Remove(key); else userPrices[key] = (lo, hi);
            try
            {
                File.WriteAllLines(userFile, userPrices.Select(kv => kv.Key + " = " + kv.Value.lo.ToString(CultureInfo.InvariantCulture) +
                    (kv.Value.hi > kv.Value.lo ? "-" + kv.Value.hi.ToString(CultureInfo.InvariantCulture) : "")));
            }
            catch (Exception ex) { Plugin.L.LogWarning("save my_prices: " + ex.Message); }
            Version++;
        }

        public static bool HasUserPrice(Entry e) => userPrices.ContainsKey(UserKey(e));

        public static void ToggleHoliday(string name)
        {
            if (!Holiday.Remove(name)) Holiday.Add(name);
            try
            {
                var lines = File.ReadAllLines(rulesFile).ToList();
                int i = lines.FindIndex(l => l.TrimStart().StartsWith("items", StringComparison.OrdinalIgnoreCase) && l.Contains("="));
                var line = "items = " + string.Join(", ", Holiday.OrderBy(x => x));
                if (i >= 0) lines[i] = line; else lines.Add(line);
                File.WriteAllLines(rulesFile, lines);
            }
            catch (Exception e) { Plugin.L.LogWarning("save holiday: " + e.Message); }
            Version++;
        }

        public static bool IsHoliday(Entry e) => Holiday.Contains(e.Name);

        static double ColorFactor(Entry e, List<string> why)
        {
            double f = 1;
            if (!string.IsNullOrEmpty(e.Color) && colorMult.TryGetValue(e.Color, out var m) && Math.Abs(m - 1) > 0.001)
            { f *= m; why.Add(Items.Title(e.Color) + " color x" + m.ToString("0.#", CultureInfo.InvariantCulture)); }
            if (e.ColorRarity > 0 && colorRarityBonus > 0)
            {
                double b = 1 + colorRarityBonus * e.ColorRarity;
                f *= b; why.Add(Items.RarityNames[e.ColorRarity] + " color +" + ((b - 1) * 100).ToString("0", CultureInfo.InvariantCulture) + "%");
            }
            return f;
        }

        public static Estimate Of(Entry e)
        {
            var est = new Estimate();
            int r = Filters.Clamp(e.Rarity);

            // 1) your own price always wins
            if (userPrices.TryGetValue(UserKey(e), out var up))
            { est.Lo = up.lo; est.Hi = up.hi; est.Manual = true; est.Why.Add("Your price"); return est; }

            // 2) exact rules
            string shinyTag = e.Shiny > 0 ? " shiny" : "";
            foreach (var key in new[] { e.BaseMarket + shinyTag, e.BaseMarket, e.Name + shinyTag, e.Name })
                if (key != null && fixedPrices.TryGetValue(key, out var fp))
                { est.Lo = fp.lo; est.Hi = fp.hi; est.Why.Add("Known price: " + key); return est; }

            // 3) holiday 2021 shinies
            if (e.Shiny > 0 && IsHoliday(e))
            {
                double t = (e.Shiny - 0.4) / 0.6;
                double f = ColorFactor(e, est.Why);
                est.Lo = Math.Min(holidayHi, holidayLo + (holidayHi - holidayLo) * 0.5 * t * f);
                est.Hi = Math.Min(holidayHi, holidayLo + (holidayHi - holidayLo) * (0.25 + 0.75 * t) * f);
                est.Why.Insert(0, "Holiday 2021 shiny " + Model.Shiny(e.Shiny));
                return est;
            }

            // 4) golden hair
            if (e.Type == ItemType.Hair && string.Equals(e.Color, "golden", StringComparison.OrdinalIgnoreCase) && e.Shiny <= 0)
            { est.Lo = goldenHairLo; est.Hi = goldenHairHi; est.Why.Add("Golden hair"); return est; }

            // 5) shiny formula
            if (e.Shiny > 0)
            {
                double t = (e.Shiny - 0.4) / 0.6;
                double lvl = 1 + (shinyTopBonus - 1) * t;
                double f = ColorFactor(e, est.Why);
                est.Lo = shinyLo[r] * lvl * f;
                est.Hi = shinyHi[r] * lvl * f;
                est.Why.Insert(0, Items.RarityNames[r] + " shiny " + Model.Shiny(e.Shiny));
                return est;
            }

            // 6) normal item: market listing if higher than the table, times color
            double cf = ColorFactor(e, est.Why);
            est.Lo = baseLo[r] * cf; est.Hi = baseHi[r] * cf;
            var mk = Prices.ValueOrNeg(e.BaseMarket);
            if (mk > est.Hi) { est.Lo = mk; est.Hi = mk * 1.2; est.Why.Insert(0, "Steam listing"); }
            else est.Why.Insert(0, Items.RarityNames[r] + " item");
            return est;
        }

        /// Writes every cosmetic the game knows to item_defs.txt (to build the holiday list).
        public static void DumpDefs()
        {
            try
            {
                var f = Path.Combine(Plugin.DataDir, "item_defs.txt");
                if (File.Exists(f)) return;
                var mgr = CosmeticsMgr.Instance;
                if (mgr == null || mgr.allCosmetics == null) return;
                var sb = new StringBuilder("defid\tname\ttype\trarity\texchange\tdescription\n");
                for (int i = 0; i < mgr.allCosmetics.Count; i++)
                {
                    var c = mgr.allCosmetics[i];
                    if (c == null) continue;
                    sb.Append(c.itemdefid).Append('\t').Append(c.name).Append('\t').Append(c.type).Append('\t').Append(c.rarity).Append('\t')
                      .Append(c.exchangeItemDefId).Append('\t').Append((c.description ?? "").Replace('\n', ' ').Replace('\t', ' ')).Append('\n');
                }
                File.WriteAllText(f, sb.ToString());
                Plugin.L.LogInfo("Wrote item_defs.txt (" + mgr.allCosmetics.Count + " items)");
            }
            catch (Exception e) { Plugin.L.LogWarning("dump defs: " + e.Message); }
        }
    }

    // ------------------------------------------------------------------ crate stats
    internal static class CrateStats
    {
        public static int Opened;
        public static readonly int[] ByRarity = new int[7];
        public static int Shinies;
        public static float BestShiny = -1;
        public static string BestShinyName = "";
        public static readonly List<string> Recent = new List<string>();
        static string file, logFile;

        public static void Load()
        {
            file = Path.Combine(Plugin.DataDir, "crate_stats.txt");
            logFile = Path.Combine(Plugin.DataDir, "crate_log.csv");
            try
            {
                if (!File.Exists(file)) return;
                foreach (var line in File.ReadAllLines(file))
                {
                    var p = line.Split('=');
                    if (p.Length != 2) continue;
                    switch (p[0])
                    {
                        case "opened": int.TryParse(p[1], out Opened); break;
                        case "shinies": int.TryParse(p[1], out Shinies); break;
                        case "bestShiny": float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out BestShiny); break;
                        case "bestShinyName": BestShinyName = p[1]; break;
                        default:
                            if (p[0].StartsWith("rarity")) { int.TryParse(p[0].Substring(6), out var i); if (i >= 0 && i < 7) int.TryParse(p[1], out ByRarity[i]); }
                            break;
                    }
                }
                if (File.Exists(logFile))
                    Recent.AddRange(File.ReadAllLines(logFile).Skip(1).Reverse().Take(8));
            }
            catch (Exception e) { Plugin.L.LogWarning("crate stats load: " + e.Message); }
        }

        public static void Record(CosmeticItem item, Props props)
        {
            try
            {
                Opened++;
                int r = Items.RarityIndex(item);
                if (r >= 0 && r < 7) ByRarity[r]++;
                float sh = Items.Shiny(props);
                var name = Items.MarketName(item, props);
                if (sh > 0)
                {
                    Shinies++;
                    if (sh > BestShiny) { BestShiny = sh; BestShinyName = name; }
                }
                var row = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + ";" + name + ";" +
                          Items.RarityNames[Math.Max(0, Math.Min(6, r))] + ";" + (sh > 0 ? (sh * 100).ToString("0", CultureInfo.InvariantCulture) + "%" : "");
                Recent.Insert(0, row);
                if (Recent.Count > 8) Recent.RemoveAt(8);

                if (!File.Exists(logFile)) File.WriteAllText(logFile, "date;item;rarity;shiny\n");
                File.AppendAllText(logFile, row + "\n");
                Save();
                Plugin.L.LogInfo("Crate opened: " + row);
            }
            catch (Exception e) { Plugin.L.LogWarning("crate record: " + e.Message); }
        }

        static void Save()
        {
            var sb = new StringBuilder();
            sb.AppendLine("opened=" + Opened);
            sb.AppendLine("shinies=" + Shinies);
            sb.AppendLine("bestShiny=" + BestShiny.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("bestShinyName=" + BestShinyName);
            for (int i = 0; i < 7; i++) sb.AppendLine("rarity" + i + "=" + ByRarity[i]);
            File.WriteAllText(file, sb.ToString());
        }
    }

    // ------------------------------------------------------------------ inventory model
    internal class Entry
    {
        public InvItem Raw;
        public ulong Uid;
        public CosmeticItem Item;
        public string Name = "?";
        public ItemType Type;
        public int Rarity;
        public string Color;
        public int ColorRarity = -1;
        public float Shiny = -1;
        public string Market, BaseMarket;
        public Props Props;
        public int Count = 1;
        Estimate est; int estVer = -1;
        public Estimate Est { get { if (est == null || estVer != Values.Version) { est = Values.Of(this); estVer = Values.Version; } return est; } }
        public double Value => Est.Mid;

    }

    internal static class Model
    {
        public static List<Entry> All = new List<Entry>();
        public static List<Entry> View = new List<Entry>();
        public static Dictionary<ulong, Entry> ByUid = new Dictionary<ulong, Entry>();
        public static int Shinies;
        public static double ViewValue, TotalValue;
        static int lastCount = -1;
        public static bool Dirty = true;

        public static void Rebuild(bool force = false)
        {
            var dict = InvMgr.inventoryItems;
            int n = dict != null ? dict.Count : 0;
            if (!force && n == lastCount && !Dirty) return;
            lastCount = n;
            var list = new List<Entry>(n);
            var byUid = new Dictionary<ulong, Entry>(n);
            int sh = 0;
            foreach (var it in Items.All())
            {
                try
                {
                    var def = Items.Def(it);
                    var p = it.field_Public_Dictionary_2_String_String_0;
                    var e = new Entry
                    {
                        Raw = it,
                        Uid = it.field_Public_SteamItemDetails_t_0.m_itemId.m_SteamItemInstanceID,
                        Item = def,
                        Props = p,
                        Name = def != null ? def.name : "?",
                        Type = def != null ? def.type : ItemType.Other,
                        Rarity = def != null ? Items.RarityIndex(def) : 0,
                        Color = Items.Color(p),
                        ColorRarity = Items.ColorRarity(p),
                        Shiny = Items.Shiny(p),
                        Market = def != null ? Items.MarketName(def, p) : null,
                        BaseMarket = def != null ? Items.BaseMarketName(def, p) : null,
                    };
                    if (e.Shiny > 0) sh++;
                    list.Add(e);
                    byUid[e.Uid] = e;
                }
                catch { }
            }
            All = list; ByUid = byUid; Shinies = sh;
            Dirty = false;
            Apply();
        }

        public static void Apply()
        {
            var kept = All.Where(Filters.Keep).ToList();
            if (Filters.Group)
                kept = kept.GroupBy(e => e.Market ?? e.Name)
                           .Select(g => { var f = g.First(); f.Count = g.Count(); return f; }).ToList();
            else foreach (var e in kept) e.Count = 1;
            kept.Sort(Filters.Compare);
            View = kept;
            ViewValue = kept.Sum(e => e.Value * e.Count);
            TotalValue = All.Sum(e => e.Value);
        }

        public static bool Equipped(Entry e)
        {
            try { return CosmeticsMgr.IsItemEquipped(e.Uid); } catch { return false; }
        }

        public static Entry Make(CosmeticItem def, Props p, InvItem raw = null)
        {
            return new Entry
            {
                Raw = raw,
                Uid = raw != null ? raw.field_Public_SteamItemDetails_t_0.m_itemId.m_SteamItemInstanceID : 0,
                Item = def,
                Props = p,
                Name = def != null ? def.name : "?",
                Type = def != null ? def.type : ItemType.Other,
                Rarity = def != null ? Items.RarityIndex(def) : 0,
                Color = Items.Color(p),
                ColorRarity = Items.ColorRarity(p),
                Shiny = Items.Shiny(p),
                Market = def != null ? Items.MarketName(def, p) : null,
                BaseMarket = def != null ? Items.BaseMarketName(def, p) : null,
            };
        }

        public static string Shiny(float s) => s.ToString("0.0", CultureInfo.InvariantCulture);

        public static int Rank(Entry e, out int of)
        {
            of = Shinies;
            return All.Count(o => o.Shiny > e.Shiny) + 1;
        }
    }

    // ------------------------------------------------------------------ filters + sorting
    internal enum SortMode { Rarity, Shiny, Price, Score, ColorRarity, Name, Color, Type }
    internal enum ShinyMode { All, Only, None }

    internal static class Filters
    {
        public static SortMode Sort = SortMode.Rarity;
        public static bool Descending = true;
        public static string Search = "";
        public static int TypeFilter = -1;
        public static ShinyMode Shiny = ShinyMode.All;
        public static int ShinyMin = 4, ShinyMax = 10; // tenths: 4 = 0.4
        public static readonly bool[] ItemRarity = new bool[7];
        public static readonly bool[] ColorRarity = new bool[7];
        public static readonly HashSet<string> Colors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static double MinPrice = 0;
        public static bool Group;
        static string file;

        public static bool RangeActive => ShinyMin > 4 || ShinyMax < 10;

        public static int ActiveCount =>
            (string.IsNullOrEmpty(Search) ? 0 : 1) + (TypeFilter >= 0 ? 1 : 0) + (Shiny != ShinyMode.All ? 1 : 0) +
            (RangeActive ? 1 : 0) + (ItemRarity.Any(b => b) ? 1 : 0) + (ColorRarity.Any(b => b) ? 1 : 0) +
            (Colors.Count > 0 ? 1 : 0) + (MinPrice > 0 ? 1 : 0);

        public static void Reset()
        {
            Search = ""; TypeFilter = -1; Shiny = ShinyMode.All; ShinyMin = 4; ShinyMax = 10; MinPrice = 0;
            Colors.Clear(); for (int i = 0; i < 7; i++) { ItemRarity[i] = false; ColorRarity[i] = false; }
        }

        public static bool Keep(Entry e)
        {
            if (TypeFilter >= 0 && (int)e.Type != TypeFilter) return false;
            if (Shiny == ShinyMode.Only && e.Shiny <= 0) return false;
            if (Shiny == ShinyMode.None && e.Shiny > 0) return false;
            if (RangeActive)
            {
                if (e.Shiny <= 0) return false;
                int t = Mathf.RoundToInt(e.Shiny * 10);
                if (t < ShinyMin || t > ShinyMax) return false;
            }
            if (ItemRarity.Any(b => b) && (e.Rarity < 0 || e.Rarity > 6 || !ItemRarity[e.Rarity])) return false;
            if (ColorRarity.Any(b => b) && (e.ColorRarity < 0 || !ColorRarity[e.ColorRarity])) return false;
            if (Colors.Count > 0 && (string.IsNullOrEmpty(e.Color) || !Colors.Contains(e.Color))) return false;
            if (MinPrice > 0 && e.Value < MinPrice) return false;
            if (!string.IsNullOrEmpty(Search))
            {
                var hay = (e.Name + " " + e.Color + " " + Items.RarityNames[Clamp(e.Rarity)] + " " + e.Type +
                           (e.Shiny > 0 ? " shiny " + Model.Shiny(e.Shiny) : "")).ToLowerInvariant();
                foreach (var w in Search.ToLowerInvariant().Split(' '))
                    if (w.Length > 0 && !hay.Contains(w)) return false;
            }
            return true;
        }

        public static int Clamp(int r) => Math.Max(0, Math.Min(6, r));

        /// Overall rarity: item rarity first, then color rarity, then shiny.
        public static float Score(Entry e) => Math.Max(0, e.Rarity) * 100f + Math.Max(0, e.ColorRarity) * 20f + Math.Max(0, e.Shiny) * 15f;

        public static int Compare(Entry a, Entry b)
        {
            int c = 0;
            switch (Sort)
            {
                case SortMode.Rarity: c = a.Rarity.CompareTo(b.Rarity); break;
                case SortMode.Shiny: c = a.Shiny.CompareTo(b.Shiny); break;
                case SortMode.Price: c = a.Value.CompareTo(b.Value); break;
                case SortMode.Score: c = Score(a).CompareTo(Score(b)); break;
                case SortMode.ColorRarity: c = a.ColorRarity.CompareTo(b.ColorRarity); break;
                case SortMode.Name: c = -string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); break;
                case SortMode.Color: c = -string.Compare(a.Color ?? "", b.Color ?? "", StringComparison.OrdinalIgnoreCase); break;
                case SortMode.Type: c = -((int)a.Type).CompareTo((int)b.Type); break;
            }
            if (Descending) c = -c;
            if (c == 0) c = b.Rarity.CompareTo(a.Rarity);
            if (c == 0) c = b.Shiny.CompareTo(a.Shiny);
            if (c == 0) c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            if (c == 0) c = a.Uid.CompareTo(b.Uid);
            return c;
        }

        public static void Changed() { Save(); Model.Apply(); }

        public static void Load()
        {
            file = Path.Combine(Plugin.DataDir, "filters.txt");
            try
            {
                if (!File.Exists(file)) return;
                foreach (var line in File.ReadAllLines(file))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i), v = line.Substring(i + 1);
                    switch (k)
                    {
                        case "sort3": Enum.TryParse(v, out Sort); break;
                        case "desc": Descending = v == "1"; break;
                        case "group": Group = v == "1"; break;
                        case "type": int.TryParse(v, out TypeFilter); break;
                        case "search": Search = v; break;
                        case "shiny": Enum.TryParse(v, out Shiny); break;
                        case "shinyMinT": int.TryParse(v, out ShinyMin); break;
                        case "shinyMaxT": int.TryParse(v, out ShinyMax); break;
                        case "minPrice": double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out MinPrice); break;
                        case "itemRarity": for (int j = 0; j < 7 && j < v.Length; j++) ItemRarity[j] = v[j] == '1'; break;
                        case "colorRarity2": for (int j = 0; j < 7 && j < v.Length; j++) ColorRarity[j] = v[j] == '1'; break;
                        case "colors": foreach (var c in v.Split('|')) if (c.Length > 0) Colors.Add(c); break;
                    }
                }
                ShinyMin = Math.Max(4, Math.Min(10, ShinyMin)); ShinyMax = Math.Max(ShinyMin, Math.Min(10, ShinyMax));
            }
            catch (Exception e) { Plugin.L.LogWarning("filters load: " + e.Message); }
        }

        public static void Save()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("sort3=" + Sort);
                sb.AppendLine("desc=" + (Descending ? 1 : 0));
                sb.AppendLine("group=" + (Group ? 1 : 0));
                sb.AppendLine("type=" + TypeFilter);
                sb.AppendLine("search=" + Search);
                sb.AppendLine("shiny=" + Shiny);
                sb.AppendLine("shinyMinT=" + ShinyMin);
                sb.AppendLine("shinyMaxT=" + ShinyMax);
                sb.AppendLine("minPrice=" + MinPrice.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("itemRarity=" + string.Concat(ItemRarity.Select(b => b ? '1' : '0')));
                sb.AppendLine("colorRarity2=" + string.Concat(ColorRarity.Select(b => b ? '1' : '0')));
                sb.AppendLine("colors=" + string.Join("|", Colors));
                File.WriteAllText(file, sb.ToString());
            }
            catch { }
        }
    }

    // ------------------------------------------------------------------ outfits
    internal class Slot { public int Def; public ulong Uid; }

    internal class Outfit
    {
        public string Name;
        public readonly Dictionary<ItemType, Slot> Slots = new Dictionary<ItemType, Slot>();
    }

    internal static class Outfits
    {
        public static readonly ItemType[] Order = { ItemType.Hat, ItemType.Hair, ItemType.Face, ItemType.Top, ItemType.Backpack, ItemType.Shoes };
        public static readonly List<Outfit> Saved = new List<Outfit>();
        public static Outfit Draft = new Outfit { Name = "" };
        public static bool Previewing;
        static string file;

        public static string SlotName(ItemType t)
        {
            switch (t)
            {
                case ItemType.Hat: return "Hat";
                case ItemType.Hair: return "Hair";
                case ItemType.Face: return "Face";
                case ItemType.Top: return "Top";
                case ItemType.Backpack: return "Back";
                case ItemType.Shoes: return "Shoes";
                default: return t.ToString();
            }
        }

        public static bool Wearable(ItemType t) => Order.Contains(t);

        static PlayerCos Model3D()
        {
            try { return InvUI.Instance != null ? InvUI.Instance.playerCosmetics : null; } catch { return null; }
        }

        /// What is equipped right now, straight from the game.
        public static Outfit Current()
        {
            var o = new Outfit { Name = "Equipped" };
            try
            {
                o.Slots[ItemType.Hat] = new Slot { Def = CosmeticsMgr.currentHatId, Uid = CosmeticsMgr.currentHatInstanceId };
                o.Slots[ItemType.Hair] = new Slot { Def = CosmeticsMgr.currentHairId, Uid = CosmeticsMgr.currentHairInstanceId };
                o.Slots[ItemType.Face] = new Slot { Def = CosmeticsMgr.currentFaceId, Uid = CosmeticsMgr.currentFaceInstanceId };
                o.Slots[ItemType.Top] = new Slot { Def = CosmeticsMgr.currentTopId, Uid = CosmeticsMgr.currentTopInstanceId };
                o.Slots[ItemType.Backpack] = new Slot { Def = CosmeticsMgr.currentBackpackId, Uid = CosmeticsMgr.currentBackpackInstanceId };
                o.Slots[ItemType.Shoes] = new Slot { Def = CosmeticsMgr.currentShoesId, Uid = CosmeticsMgr.currentShoesInstanceId };
            }
            catch (Exception e) { Plugin.L.LogWarning("read equipped: " + e.Message); }
            return o;
        }

        public static void ResetDraft()
        {
            var cur = Current();
            Draft = new Outfit { Name = Draft.Name };
            foreach (var kv in cur.Slots) Draft.Slots[kv.Key] = kv.Value;
        }

        public static Entry EntryOf(Slot s) => s != null && Model.ByUid.TryGetValue(s.Uid, out var e) ? e : null;

        /// Shows an item on the menu character and puts it in the outfit editor.
        public static void TryOn(Entry e)
        {
            if (e?.Item == null || !Wearable(e.Type)) return;
            Draft.Slots[e.Type] = new Slot { Def = e.Item.itemdefid, Uid = e.Uid };
            Show(e.Item, e.Props);
            Previewing = true;
        }

        /// Empty slot: put the character's default piece back (nothing on the head, bare feet...).
        static Renderer RendOf(PlayerCos pc, ItemType t)
        {
            switch (t)
            {
                case ItemType.Hat: return pc.hatRend;
                case ItemType.Hair: return pc.hairRend;
                case ItemType.Face: return pc.faceRend;
                case ItemType.Shoes: return pc.shoeRend;
                case ItemType.Top: return pc.topRend;
                case ItemType.Backpack: return pc.backRend;
            }
            return null;
        }

        static void SetVisible(PlayerCos pc, ItemType t, bool on)
        {
            try { var r = RendOf(pc, t); if (r != null) r.enabled = on; } catch { }
        }

        /// Empty slot: put the character's default piece back, or hide the slot when there is none
        /// (e.g. no hat at all).
        static void ShowDefault(ItemType t)
        {
            var pc = Model3D();
            if (pc == null) return;
            try
            {
                var none = new Props();
                CosmeticItem def = null;
                switch (t)
                {
                    case ItemType.Hat: def = pc.defaultHat; break;
                    case ItemType.Hair: def = pc.defaultHair; break;
                    case ItemType.Face: def = pc.defaultFace; break;
                    case ItemType.Shoes: def = pc.defaultShoes; break;
                    case ItemType.Top: def = pc.defaultTop; break;
                    case ItemType.Backpack: def = pc.defaultBackpack; break;
                }
                if (def == null) { SetVisible(pc, t, false); return; }
                SetVisible(pc, t, true);
                switch (t)
                {
                    case ItemType.Hat: pc.SetHat(def, none); break;
                    case ItemType.Hair: pc.SetHair(def, none); break;
                    case ItemType.Face: pc.SetFace(def, none); break;
                    case ItemType.Shoes: pc.SetShoes(def, none); break;
                    case ItemType.Top: pc.SetTop(def, none); break;
                    case ItemType.Backpack: pc.SetBackpack(def, none); break;
                }
            }
            catch (Exception ex) { Plugin.L.LogWarning("default " + t + ": " + ex.Message); }
        }

        static void Show(CosmeticItem item, Props props)
        {
            var pc = Model3D();
            if (pc == null || item == null) return;
            try
            {
                SetVisible(pc, item.type, true);
                switch (item.type)
                {
                    case ItemType.Hair: pc.SetHair(item, props); break;
                    case ItemType.Hat: pc.SetHat(item, props); break;
                    case ItemType.Face: pc.SetFace(item, props); break;
                    case ItemType.Shoes: pc.SetShoes(item, props); break;
                    case ItemType.Top: pc.SetTop(item, props); break;
                    case ItemType.Backpack: pc.SetBackpack(item, props); break;
                }
            }
            catch (Exception ex) { Plugin.L.LogWarning("show item: " + ex.Message); }
        }

        /// Shows a whole outfit on the menu character without equipping it.
        public static void Preview(Outfit o)
        {
            RestoreModel();
            Draft = new Outfit { Name = o.Name };
            foreach (var kv in o.Slots) Draft.Slots[kv.Key] = kv.Value;
            foreach (var t in Order)
            {
                var e = EntryOf(Draft.Slots.TryGetValue(t, out var s) ? s : null);
                if (e != null) Show(e.Item, e.Props); else ShowDefault(t);
            }
            Previewing = true;
        }

        public static void RestoreModel()
        {
            try
            {
                var mgr = CosmeticsMgr.Instance;
                var pc = Model3D();
                if (mgr != null && pc != null)
                {
                    foreach (var t in Order) SetVisible(pc, t, true);
                    pc.SetCosmetics(mgr.GetDrip());
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("restore model: " + e.Message); }
        }

        public static void StopPreview()
        {
            if (!Previewing) return;
            Previewing = false;
            RestoreModel();
            ResetDraft();
        }

        /// Equips every slot of an outfit for real (works in the menu and in lobbies).
        public static int Wear(Outfit o)
        {
            int n = 0;
            foreach (var t in Order)
            {
                if (!o.Slots.TryGetValue(t, out var s)) continue;
                bool owned = s.Uid == 0 || Model.ByUid.ContainsKey(s.Uid);
                if (!owned) { Plugin.L.LogWarning("outfit " + o.Name + ": you no longer own the " + SlotName(t) + " item"); continue; }
                try { CosmeticsMgr.SetItem(s.Def, s.Uid, t); n++; }
                catch (Exception e) { Plugin.L.LogWarning("equip " + t + ": " + e.Message); }
            }
            var mgr = CosmeticsMgr.Instance;
            try { mgr?.RefreshCurrentDrip(); } catch { }
            try { mgr?.RefreshLobbyPlayer(); } catch { }
            Previewing = false;
            RestoreModel();
            try { if (InvUI.Instance != null && InvUI.Instance.gameObject.activeInHierarchy) InvUI.Instance.RefreshInventory(); } catch { }
            Model.Dirty = true;
            Persist();
            ResetDraft();
            Plugin.L.LogInfo("Wearing outfit '" + o.Name + "' (" + n + " slots)");
            return n;
        }

        /// Writes what is equipped now into the game's save file, so it survives a restart.
        static void Persist()
        {
            try
            {
                var sm = SaveManager.Instance;
                var st = sm?.state;
                if (st == null) return;
                st.hatDefId = CosmeticsMgr.currentHatId; st.hat = CosmeticsMgr.currentHatInstanceId;
                st.hairDefId = CosmeticsMgr.currentHairId; st.hair = CosmeticsMgr.currentHairInstanceId;
                st.faceDefId = CosmeticsMgr.currentFaceId; st.face = CosmeticsMgr.currentFaceInstanceId;
                st.shoesDefId = CosmeticsMgr.currentShoesId; st.shoes = CosmeticsMgr.currentShoesInstanceId;
                st.topDefId = CosmeticsMgr.currentTopId; st.top = CosmeticsMgr.currentTopInstanceId;
                st.backpackDefId = CosmeticsMgr.currentBackpackId; st.backpack = CosmeticsMgr.currentBackpackInstanceId;
                sm.Save();
            }
            catch (Exception e) { Plugin.L.LogWarning("save outfit: " + e.Message); }
        }

        public static void Equip(Entry e)
        {
            if (e?.Item == null || !Wearable(e.Type)) return;
            var o = Current();
            o.Name = e.Name;
            o.Slots.Clear();
            o.Slots[e.Type] = new Slot { Def = e.Item.itemdefid, Uid = e.Uid };
            Wear(o);
            ResetDraft();
        }

        public static void SaveDraft(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) name = "Outfit " + (Saved.Count + 1);
            var o = new Outfit { Name = name.Trim() };
            foreach (var kv in Draft.Slots) o.Slots[kv.Key] = kv.Value;
            int i = Saved.FindIndex(x => string.Equals(x.Name, o.Name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) Saved[i] = o; else Saved.Add(o);
            Save();
        }

        public static void Delete(Outfit o) { Saved.Remove(o); Save(); }

        public static void Move(Outfit o, int dir)
        {
            int i = Saved.IndexOf(o), j = i + dir;
            if (i < 0 || j < 0 || j >= Saved.Count) return;
            Saved[i] = Saved[j]; Saved[j] = o; Save();
        }

        public static void Load()
        {
            file = Path.Combine(Plugin.DataDir, "outfits.txt");
            try
            {
                if (!File.Exists(file)) return;
                foreach (var line in File.ReadAllLines(file))
                {
                    var parts = line.Split('|');
                    if (parts.Length < 2) continue;
                    var o = new Outfit { Name = parts[0] };
                    foreach (var p in parts.Skip(1))
                    {
                        var f = p.Split(':');
                        if (f.Length != 3 || !Enum.TryParse(f[0], out ItemType t)) continue;
                        o.Slots[t] = new Slot { Def = int.Parse(f[1], CultureInfo.InvariantCulture), Uid = ulong.Parse(f[2], CultureInfo.InvariantCulture) };
                    }
                    Saved.Add(o);
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("outfits load: " + e.Message); }
        }

        static void Save()
        {
            try
            {
                File.WriteAllLines(file, Saved.Select(o => o.Name.Replace("|", "/") + "|" +
                    string.Join("|", o.Slots.Select(kv => kv.Key + ":" + kv.Value.Def.ToString(CultureInfo.InvariantCulture) + ":" + kv.Value.Uid.ToString(CultureInfo.InvariantCulture)))));
            }
            catch (Exception e) { Plugin.L.LogWarning("outfits save: " + e.Message); }
        }
    }

    // ------------------------------------------------------------------ harmony patches
    internal static class Patches
    {
        internal static readonly Dictionary<IntPtr, (ItemSlot slot, string baseText, Entry entry)> Slots =
            new Dictionary<IntPtr, (ItemSlot, string, Entry)>();
        internal static ItemSlot Hovered;

        [HarmonyPostfix, HarmonyPatch(typeof(InvUI), nameof(InvUI.OnDisable))]
        static void InventoryClosed() { Outfits.StopPreview(); Hovered = null; Slots.Clear(); ShinyBehaviour.CloseWindow(); }

        [HarmonyPostfix, HarmonyPatch(typeof(CosmeticsMgr), nameof(CosmeticsMgr.InventoryUpdated))]
        static void InvChanged() { Model.Dirty = true; }

        [HarmonyPostfix, HarmonyPatch(typeof(Tooltip), nameof(Tooltip.Show))]
        static void TooltipShow(Tooltip __instance, CosmeticItem __0, Props __1)
        {
            try
            {
                if (__instance == null || __0 == null || __instance.descriptionText == null) return;
                __instance.descriptionText.text += Inspector.Build(__0, __1);
            }
            catch (Exception e) { Plugin.L.LogWarning("tooltip: " + e.Message); }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(ItemSlot), nameof(ItemSlot.SetItem))]
        static void SlotSet(ItemSlot __instance, CosmeticItem __0, Props __1)
        {
            try
            {
                if (__instance == null || __instance.itemTags == null || __0 == null) return;
                var e = Model.Make(__0, __1);
                Slots[__instance.Pointer] = (__instance, __instance.itemTags.text, e);
            }
            catch (Exception e) { Plugin.L.LogWarning("slot: " + e.Message); }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(ItemSlot), nameof(ItemSlot.OnPointerEnter))]
        static void SlotEnter(ItemSlot __instance) { Hovered = __instance; }

        [HarmonyPostfix, HarmonyPatch(typeof(ItemSlot), nameof(ItemSlot.OnPointerExit))]
        static void SlotExit(ItemSlot __instance) { if (Hovered != null && Hovered.Pointer == __instance.Pointer) Hovered = null; }

        [HarmonyPostfix, HarmonyPatch(typeof(CrateOpener), nameof(CrateOpener.OpenNewCrate))]
        static void CrateOpened(CosmeticItem __0, Props __2) { CrateStats.Record(__0, __2); Model.Dirty = true; }
    }

    /// Clicking a player in the game's player list also opens their drip. Patched on its own, so a
    /// problem here can never take the inventory patches down.
    internal static class DripPatches
    {
        [HarmonyPostfix, HarmonyPatch(typeof(PlayerWindow), nameof(PlayerWindow.SetPlayer))]
        static void PlayerPicked(ulong __0, Vector3 __2)
        {
            try { DripBehaviour.Inspect(__0, __2); }
            catch (Exception e) { Plugin.L.LogWarning("drip: " + e.Message); }
        }
    }

    internal static class Inspector
    {
        public static string Build(CosmeticItem item, Props props)
        {
            var sb = new StringBuilder("\n<size=85%>");
            float sh = Items.Shiny(props);
            int cr = Items.ColorRarity(props);
            if (cr >= 0) sb.Append("\nColor rarity: <color=").Append(Items.RarityColor(cr)).Append('>').Append(Items.RarityNames[cr]).Append("</color>");
            if (sh > 0 && Model.Shinies > 0)
                sb.Append("\nShiny rank: #").Append(Model.All.Count(e => e.Shiny > sh) + 1).Append(" / ").Append(Model.Shinies);
            int same = Model.All.Count(e => e.Item != null && e.Item.itemdefid == item.itemdefid);
            if (same > 1) sb.Append("\nOwned: ").Append(same);
            {
                var e = Model.Make(item, props);
                sb.Append("\nValue: <color=#5BE35B>").Append(e.Est.Text).Append("</color>");
                if (Values.IsHoliday(e)) sb.Append("  <color=#F5D02A>Holiday 2021</color>");
            }
            sb.Append("</size>");
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------------ look & feel (Crab Game palette)
    internal static class Ui
    {
        public static bool Ready;
        public static Font F;
        public static GUIStyle Txt, TxtB, TxtC, TxtCB, Dim, DimC, Head, Big, Tab, TabOn, Btn, BtnBlue, BtnGreen, BtnRed, Field, Tag;
        public static Texture2D White;

        // colors sampled from the game's own inventory screen
        public static readonly Color Panel = C(0x3B, 0x3B, 0x52);
        public static readonly Color Inner = C(0x2C, 0x2C, 0x3C);
        public static readonly Color Cell = C(0x26, 0x26, 0x33);
        public static readonly Color CellHi = C(0x34, 0x34, 0x47);
        public static readonly Color TabBar = C(0x5E, 0x5E, 0x78);
        public static readonly Color Blue = C(0x2F, 0x3B, 0xC8);
        public static readonly Color Market = C(0x1E, 0x6E, 0xFF);
        public static readonly Color Green = C(0x1E, 0xBE, 0x1E);
        public static readonly Color Red = C(0xE5, 0x1A, 0x1A);
        public static readonly Color Gold = C(0xF5, 0xD0, 0x2A);
        public static readonly Color TextDim = C(0xB9, 0xB9, 0xC9);

        static Color C(int r, int g, int b) => new Color(r / 255f, g / 255f, b / 255f, 1f);

        static Texture2D Tex(Color c)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        static GUIStyle S(int size, TextAnchor a, bool bold, Color col, Color? bg = null, Color? hover = null, GUIStyle from = null)
        {
            var s = from != null ? new GUIStyle(from) : new GUIStyle();
            if (F != null) s.font = F;
            s.fontSize = size; s.alignment = a; s.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            s.richText = true; s.wordWrap = false; s.clipping = TextClipping.Clip;
            if (bg.HasValue)
            {
                var t = Tex(bg.Value); var h = Tex(hover ?? bg.Value);
                s.normal.background = t; s.onNormal.background = t; s.hover.background = h; s.onHover.background = h;
                s.active.background = h; s.onActive.background = h; s.focused.background = t; s.onFocused.background = t;
            }
            foreach (var st in new[] { s.normal, s.hover, s.active, s.onNormal, s.onHover, s.onActive, s.focused, s.onFocused }) st.textColor = col;
            return s;
        }

        public static void Init()
        {
            if (Ready) return;
            White = Texture2D.whiteTexture;
            try { F = Font.CreateDynamicFontFromOSFont(new[] { "Bahnschrift", "Segoe UI Semibold", "Segoe UI", "Arial" }, 16); } catch { F = null; }
            var w = Color.white;
            Txt = S(15, TextAnchor.MiddleLeft, false, w);
            TxtB = S(15, TextAnchor.MiddleLeft, true, w);
            TxtC = S(15, TextAnchor.MiddleCenter, false, w);
            TxtCB = S(15, TextAnchor.MiddleCenter, true, w);
            Dim = S(13, TextAnchor.MiddleLeft, false, TextDim);
            DimC = S(13, TextAnchor.MiddleCenter, false, TextDim);
            Head = S(13, TextAnchor.MiddleLeft, true, TextDim);
            Big = S(26, TextAnchor.MiddleLeft, true, w);
            Tab = S(17, TextAnchor.MiddleCenter, true, w, TabBar, C(0x6E, 0x6E, 0x8A));
            TabOn = S(17, TextAnchor.MiddleCenter, true, w, Blue, Blue);
            Btn = S(15, TextAnchor.MiddleCenter, true, w, C(0x4A, 0x4A, 0x62), C(0x58, 0x58, 0x74));
            BtnBlue = S(16, TextAnchor.MiddleCenter, true, w, Market, C(0x3D, 0x82, 0xFF));
            BtnGreen = S(16, TextAnchor.MiddleCenter, true, w, Green, C(0x2C, 0xD2, 0x2C));
            BtnRed = S(15, TextAnchor.MiddleCenter, true, w, C(0xB0, 0x24, 0x24), Red);
            Field = S(15, TextAnchor.MiddleLeft, false, w, Inner, Inner, GUI.skin.textField);
            Tag = S(11, TextAnchor.MiddleCenter, true, Color.white);
            Ready = true;
        }

        public static void Fill(Rect r, Color c) { var o = GUI.color; GUI.color = c; GUI.DrawTexture(r, White); GUI.color = o; }

        public static void Frame(Rect r, Color c, float t)
        {
            Fill(new Rect(r.x, r.y, r.width, t), c); Fill(new Rect(r.x, r.yMax - t, r.width, t), c);
            Fill(new Rect(r.x, r.y, t, r.height), c); Fill(new Rect(r.xMax - t, r.y, t, r.height), c);
        }

        public static Color Rar(int r) { ColorUtility.TryParseHtmlString(Items.RarityColor(r), out var c); return c; }
        public static string Hex(int r) => Items.RarityColor(r);

        public static Color ColorOf(string name)
        {
            var g = Items.GameColor(name);
            return g ?? Color.gray;
        }

        public static void Swatch(Rect r, string color)
        {
            Fill(r, new Color(0, 0, 0, 0.6f));
            Fill(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2), ColorOf(color));
        }

        public static void Icon(Rect r, Entry e)
        {
            try
            {
                var icon = e?.Item != null ? e.Item.icon : null;
                if (icon != null) GUI.DrawTexture(r, icon, ScaleMode.ScaleToFit, true);
            }
            catch { }
        }

        /// The game's red round close button, drawn square-ish.
        public static bool Close(Rect r) => GUI.Button(r, "X", BtnRed);
    }

    // ------------------------------------------------------------------ main behaviour
    public class ShinyBehaviour : MonoBehaviour
    {
        public ShinyBehaviour(IntPtr ptr) : base(ptr) { }

        static bool open, quick;
        static Behaviour eventSystem;
        static CursorLockMode oldLock; static bool oldVisible;

        int tab; // 0 inventory, 1 outfits, 2 stats
        Vector2 gridScroll, sideScroll, outfitScroll, quickScroll;
        string searchBox, outfitName = "";
        float searchAt = -1, nextSlotRefresh, nextModel, toastUntil;
        string toast = "";
        Entry selected, hovered, priceFor;
        string priceBox = "";
        List<(string name, int count)> colorList = new List<(string, int)>();
        bool mouseInGrid;
        Outfit armedDelete; float armedUntil;

        const float S1080 = 1080f;

        internal static bool Busy => open || quick;

        static bool InventoryOpen()
        {
            var ui = InvUI.Instance;
            try { return ui != null && ui.gameObject.activeInHierarchy; } catch { return false; }
        }

        public static void CloseWindow()
        {
            if (!open) return;
            open = false;
            try { if (eventSystem != null) eventSystem.enabled = true; } catch { }
            eventSystem = null;
        }

        void OpenWindow()
        {
            open = true;
            Model.Rebuild(true);
            Values.DumpDefs();
            Outfits.ResetDraft();
            try
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                if (es != null) { eventSystem = es; es.enabled = false; }
            }
            catch { }
        }

        void ToggleQuick()
        {
            quick = !quick;
            try
            {
                if (quick)
                {
                    Model.Rebuild(true);
                    oldLock = Cursor.lockState; oldVisible = Cursor.visible;
                    Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
                }
                else { Cursor.lockState = oldLock; Cursor.visible = oldVisible; }
            }
            catch { }
        }

        void Toast(string t) { toast = t; toastUntil = Time.unscaledTime + 3f; }

        public void Update()
        {
            try { Prices.Pump(); } catch { }
            bool inv = InventoryOpen();
            bool typing = false;
            try { typing = GUIUtility.keyboardControl != 0; } catch { }

            try
            {
                if (!typing && Input.GetKeyDown(Plugin.OutfitKey.Value) && !open && !DripBehaviour.PanelOpen) ToggleQuick();
                if (quick)
                {
                    try { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; } catch { }
                    if (Input.GetKeyDown(KeyCode.Escape)) ToggleQuick();
                    for (int i = 0; i < 9 && i < Outfits.Saved.Count; i++)
                        if (Input.GetKeyDown(KeyCode.Alpha1 + i)) { Outfits.Wear(Outfits.Saved[i]); Toast("Wearing " + Outfits.Saved[i].Name); ToggleQuick(); break; }
                }
            }
            catch { }

            if (!inv) { if (open) CloseWindow(); return; }
            if (quick) ToggleQuick();

            try
            {
                if (!typing && Input.GetKeyDown(Plugin.PanelKey.Value)) { if (open) CloseWindow(); else OpenWindow(); }
                if (!typing && open && Input.GetKeyDown(KeyCode.Escape)) CloseWindow();
                if (!typing && Input.GetKeyDown(Plugin.PreviewKey.Value))
                {
                    if (open && (hovered ?? selected) != null) Outfits.TryOn(hovered ?? selected);
                    else if (!open && Patches.Hovered != null && Patches.Hovered.item != null)
                    {
                        Model.Rebuild();
                        var h = Model.All.FirstOrDefault(e => e.Item != null && e.Item.itemdefid == Patches.Hovered.item.itemdefid &&
                                                              e.Market == Items.MarketName(Patches.Hovered.item, Patches.Hovered.properties));
                        if (h != null) Outfits.TryOn(h);
                    }
                }
                if (!typing && Input.GetKeyDown(Plugin.ResetKey.Value)) Outfits.StopPreview();
            }
            catch { }

            if (searchAt > 0 && Time.unscaledTime - searchAt > 0.3f) { searchAt = -1; Filters.Search = (searchBox ?? "").Trim(); Filters.Changed(); }
            if (Time.unscaledTime >= nextModel) { nextModel = Time.unscaledTime + 2f; Model.Rebuild(); ScanColors(); }
            if (Time.unscaledTime >= nextSlotRefresh) { nextSlotRefresh = Time.unscaledTime + 0.75f; RefreshSlotPrices(); }
        }

        void ScanColors()
        {
            colorList = Model.All.Where(e => !string.IsNullOrEmpty(e.Color))
                .GroupBy(e => e.Color, StringComparer.OrdinalIgnoreCase)
                .Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ToList();
        }

        static void RefreshSlotPrices()
        {
            var dead = new List<IntPtr>();
            foreach (var kv in Patches.Slots)
            {
                try
                {
                    var (slot, baseText, e) = kv.Value;
                    if (slot == null || slot.itemTags == null) { dead.Add(kv.Key); continue; }
                    var est = e.Est;
                    if (est.Hi <= 0) continue;
                    var wanted = baseText + "\n<color=" + (est.Manual ? "#7FD3FF" : est.Hi >= 50 ? "#F5D02A" : "#5BE35B") + ">" + est.Text + "</color>";
                    if (slot.itemTags.text != wanted) slot.itemTags.text = wanted;
                }
                catch { dead.Add(kv.Key); }
            }
            foreach (var k in dead) Patches.Slots.Remove(k);
        }

        // ============================================================ GUI root
        public void OnGUI()
        {
            bool inv = InventoryOpen();
            if (!inv && !quick && Time.unscaledTime > toastUntil) return;
            try
            {
                Ui.Init();
                float s = Screen.height / S1080;
                var oldM = GUI.matrix;
                GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1));
                float sw = Screen.width / s;

                if (quick) DrawQuick(sw);
                else if (inv && !open) DrawLauncher(sw);
                else if (inv && open) DrawWindow(sw);

                if (Time.unscaledTime < toastUntil)
                {
                    var tr = new Rect(sw / 2 - 220, 40, 440, 44);
                    Ui.Fill(tr, Ui.Panel); Ui.Fill(new Rect(tr.x, tr.yMax - 3, tr.width, 3), Ui.Green);
                    GUI.Label(tr, toast, Ui.TxtCB);
                }
                GUI.matrix = oldM;
            }
            catch (Exception e) { Plugin.L.LogWarning("gui: " + e); CloseWindow(); quick = false; }
        }

        void DrawLauncher(float sw)
        {
            var b = new Rect(sw - 236, 24, 212, 44);
            if (GUI.Button(b, "ShinyTools  <size=12>[" + Plugin.PanelKey.Value + "]</size>", Ui.BtnBlue)) OpenWindow();
            if (Outfits.Previewing && GUI.Button(new Rect(sw - 236, 74, 212, 36), "Reset preview  <size=12>[" + Plugin.ResetKey.Value + "]</size>", Ui.Btn)) Outfits.StopPreview();
        }

        void DrawWindow(float sw)
        {
            float ww = Mathf.Min(sw * 0.68f, 1320f);
            var win = new Rect(20, 20, ww, S1080 - 40);
            Ui.Fill(win, Ui.Panel);

            // tab bar in the game's style
            var bar = new Rect(win.x + 12, win.y + 12, win.width - 24, 58);
            Ui.Fill(bar, Ui.TabBar);
            string[] tabs = { "Inventory", "Outfits", "Stats" };
            for (int i = 0; i < tabs.Length; i++)
                if (GUI.Button(new Rect(bar.x + i * 150, bar.y, 150, bar.height), tabs[i], tab == i ? Ui.TabOn : Ui.Tab)) tab = i;

            if (GUI.Button(new Rect(bar.x + 470, bar.y + 10, 150, 38), "<color=#F5D02A><b>" + Model.Shinies + "</b> shiny</color>", Ui.Btn))
            {
                Filters.Reset(); searchBox = ""; Filters.Shiny = ShinyMode.Only; Filters.Sort = SortMode.Shiny; Filters.Descending = true;
                Filters.Changed(); tab = 0; gridScroll = Vector2.zero;
            }
            var info = "<b>" + Model.All.Count + "</b> items";
            if (Model.TotalValue > 0) info += "    est. value <color=#5BE35B><b>" + Estimate.Money(Model.TotalValue) + "</b></color>";
            GUI.Label(new Rect(bar.x + 636, bar.y, bar.width - 900, bar.height), info, Ui.Txt);
            GUI.Label(new Rect(bar.xMax - 250, bar.y, 190, bar.height), "<b>ShinyTools</b> <size=11>v" + Plugin.Version + "\nby " + Plugin.Author + "</size>", Ui.Dim);
            if (Ui.Close(new Rect(bar.xMax - 50, bar.y + 9, 40, 40))) CloseWindow();

            var body = new Rect(win.x + 12, bar.yMax + 12, win.width - 24, win.yMax - bar.yMax - 24);
            if (tab == 0) DrawInventory(body);
            else if (tab == 1) DrawOutfits(body);
            else DrawStats(body);

            // outfit editor strip next to the character while previewing
            if (Outfits.Previewing) DrawPreviewStrip(new Rect(win.xMax + 20, win.y, Mathf.Min(360, sw - win.xMax - 40), 300));
        }

        void DrawPreviewStrip(Rect r)
        {
            Ui.Fill(new Rect(r.x, r.y, r.width, 112), new Color(Ui.Panel.r, Ui.Panel.g, Ui.Panel.b, 0.92f));
            GUI.Label(new Rect(r.x + 14, r.y + 8, r.width - 28, 24), "Preview", Ui.TxtB);
            GUI.Label(new Rect(r.x + 14, r.y + 30, r.width - 28, 20), "Not equipped yet", Ui.Dim);
            float bw = (r.width - 40) / 2;
            if (GUI.Button(new Rect(r.x + 14, r.y + 60, bw, 38), "Equip all", Ui.BtnGreen))
            { Outfits.Wear(Outfits.Draft); Toast("Outfit equipped"); }
            if (GUI.Button(new Rect(r.x + 26 + bw, r.y + 60, bw, 38), "Reset  [" + Plugin.ResetKey.Value + "]", Ui.Btn)) Outfits.StopPreview();
        }

        // ------------------------------------------------------------ inventory tab
        void DrawInventory(Rect body)
        {
            const float sideW = 310;
            DrawFilters(new Rect(body.x, body.y, sideW, body.height));
            float x = body.x + sideW + 12, w = body.width - sideW - 12;
            DrawToolbar(new Rect(x, body.y, w, 96));
            float top = body.y + 104;
            if (Filters.ActiveCount > 0) { DrawActiveFilters(new Rect(x, top, w, 34)); top += 42; }
            float detailH = 176;
            var grid = new Rect(x, top, w, body.yMax - top - detailH - 10);
            DrawGrid(grid);
            DrawDetail(new Rect(x, grid.yMax + 10, w, detailH));
        }

        void DrawToolbar(Rect r)
        {
            GUI.SetNextControlName("st_search");
            var ns = GUI.TextField(new Rect(r.x, r.y, 380, 40), searchBox ?? "", Ui.Field);
            if (string.IsNullOrEmpty(ns) && GUI.GetNameOfFocusedControl() != "st_search")
                GUI.Label(new Rect(r.x + 10, r.y, 360, 40), "Search name, color, rarity...", Ui.Dim);
            if (ns != searchBox) { searchBox = ns; searchAt = Time.unscaledTime; }

            string res = "<b>" + Model.View.Count + "</b> shown";
            if (Filters.ActiveCount > 0) res += "   <color=#B9B9C9>" + Filters.ActiveCount + " filter" + (Filters.ActiveCount > 1 ? "s" : "") + "</color>";
            if (Model.ViewValue > 0) res += "   <color=#5BE35B>" + Estimate.Money(Model.ViewValue) + "</color>";
            GUI.Label(new Rect(r.x + 396, r.y, r.width - 396, 40), res, Ui.Txt);

            var types = new (int t, string n)[] {
                (-1, "All"), ((int)ItemType.Hair, "Hair"), ((int)ItemType.Hat, "Hats"), ((int)ItemType.Face, "Face"),
                ((int)ItemType.Shoes, "Shoes"), ((int)ItemType.Top, "Tops"), ((int)ItemType.Backpack, "Back"),
                ((int)ItemType.Box, "Boxes"), ((int)ItemType.Other, "Other") };
            var tb = new Rect(r.x, r.y + 50, r.width, 46);
            Ui.Fill(tb, Ui.TabBar);
            float w = tb.width / types.Length;
            for (int i = 0; i < types.Length; i++)
            {
                var t = types[i];
                int n = t.t < 0 ? Model.All.Count : Model.All.Count(e => (int)e.Type == t.t);
                if (GUI.Button(new Rect(tb.x + i * w, tb.y, w, tb.height), t.n + " <size=11><color=#C8C8DA>" + n + "</color></size>",
                    Filters.TypeFilter == t.t ? Ui.TabOn : Ui.Tab)) { Filters.TypeFilter = t.t; Filters.Changed(); gridScroll = Vector2.zero; }
            }
        }

        /// Every active filter as a removable chip, so nothing hides items silently.
        void DrawActiveFilters(Rect r)
        {
            var chips = new List<(string label, Action clear)>();
            if (!string.IsNullOrEmpty(Filters.Search)) chips.Add(("Search: " + Filters.Search, () => { Filters.Search = ""; searchBox = ""; }));
            if (Filters.TypeFilter >= 0) chips.Add(("Type: " + Outfits.SlotName((ItemType)Filters.TypeFilter), () => Filters.TypeFilter = -1));
            if (Filters.Shiny == ShinyMode.Only) chips.Add(("Shiny only", () => Filters.Shiny = ShinyMode.All));
            if (Filters.Shiny == ShinyMode.None) chips.Add(("No shiny", () => Filters.Shiny = ShinyMode.All));
            if (Filters.RangeActive) chips.Add(("Shiny " + (Filters.ShinyMin / 10f).ToString("0.0", CultureInfo.InvariantCulture) + " - " + (Filters.ShinyMax / 10f).ToString("0.0", CultureInfo.InvariantCulture), () => { Filters.ShinyMin = 4; Filters.ShinyMax = 10; }));
            for (int i = 0; i < 7; i++) { int k = i; if (Filters.ItemRarity[i]) chips.Add(("Rarity: " + Items.RarityNames[i], () => Filters.ItemRarity[k] = false)); }
            for (int i = 0; i < 7; i++) { int k = i; if (Filters.ColorRarity[i]) chips.Add(("Color rarity: " + Items.RarityNames[i], () => Filters.ColorRarity[k] = false)); }
            foreach (var c in Filters.Colors.ToList()) chips.Add(("Color: " + c, () => Filters.Colors.Remove(c)));
            if (Filters.MinPrice > 0) chips.Add(("Value over " + Estimate.Money(Filters.MinPrice), () => Filters.MinPrice = 0));

            float x = r.x;
            bool changed = false;
            foreach (var (label, clear) in chips)
            {
                float w = Math.Min(260, 40 + label.Length * 8.2f);
                if (x + w > r.xMax - 110) break;
                if (GUI.Button(new Rect(x, r.y, w, r.height), label + "   <b>x</b>", Ui.TabOn)) { clear(); changed = true; }
                x += w + 6;
            }
            if (GUI.Button(new Rect(r.xMax - 104, r.y, 104, r.height), "Clear all", Ui.BtnRed)) { Filters.Reset(); searchBox = ""; changed = true; }
            if (changed) { Filters.Changed(); gridScroll = Vector2.zero; }
        }

        void DrawGrid(Rect area)
        {
            Ui.Fill(area, Ui.Inner);
            const float cw = 148, ch = 196, gap = 12;
            int cols = Math.Max(1, (int)((area.width - 22) / (cw + gap)));
            float startX = (area.width - 18 - (cols * (cw + gap) - gap)) / 2;
            int rows = (Model.View.Count + cols - 1) / cols;
            float contentH = rows * (ch + gap) + gap;

            var ev = Event.current;
            if (ev != null && ev.type == EventType.ScrollWheel && area.Contains(ev.mousePosition))
            { gridScroll.y = Mathf.Clamp(gridScroll.y + ev.delta.y * 40, 0, Math.Max(0, contentH - area.height)); ev.Use(); }

            mouseInGrid = ev != null && area.Contains(ev.mousePosition);
            gridScroll = GUI.BeginScrollView(area, gridScroll, new Rect(0, 0, area.width - 18, contentH));
            hovered = null;
            int first = Math.Max(0, (int)(gridScroll.y / (ch + gap)) - 1);
            int last = Math.Min(rows - 1, (int)((gridScroll.y + area.height) / (ch + gap)) + 1);
            for (int row = first; row <= last; row++)
                for (int c = 0; c < cols; c++)
                {
                    int i = row * cols + c;
                    if (i >= Model.View.Count) break;
                    DrawCard(new Rect(startX + c * (cw + gap), gap + row * (ch + gap), cw, ch), Model.View[i]);
                }
            GUI.EndScrollView(true);
            if (Model.View.Count == 0) GUI.Label(area, "No items match these filters", Ui.DimC);
        }

        [UnhollowerBaseLib.Attributes.HideFromIl2Cpp] void DrawCard(Rect r, Entry e)
        {
            var ev = Event.current;
            bool hover = mouseInGrid && ev != null && r.Contains(ev.mousePosition);
            if (hover) hovered = e;
            bool sel = selected != null && selected.Uid == e.Uid;

            // icon box with rarity frame, like the game's own slots
            var box = new Rect(r.x, r.y, r.width, 112);
            Ui.Fill(box, hover || sel ? Ui.CellHi : Ui.Cell);
            Ui.Frame(box, Ui.Rar(e.Rarity), sel ? 4 : 2);
            Ui.Icon(new Rect(box.x + 14, box.y + 8, box.width - 28, box.height - 16), e);

            if (Model.Equipped(e))
            {
                var er = new Rect(box.x + 2, box.yMax - 22, box.width - 4, 20);
                Ui.Fill(er, new Color(0, 0, 0, 0.55f));
                GUI.Label(er, "<color=#F5D02A>EQUIPPED</color>", Ui.TxtCB);
            }
            if (e.Count > 1) GUI.Label(new Rect(box.xMax - 44, box.y + 4, 40, 20), "x" + e.Count, Ui.TxtCB);
            if (e.Shiny > 0 && Values.IsHoliday(e)) Tag(new Rect(box.x + 4, box.y + 4, 62, 18), "XMAS 21", new Color(0.80f, 0.12f, 0.12f), Color.white);
            else if (string.Equals(e.Color, "golden", StringComparison.OrdinalIgnoreCase)) Tag(new Rect(box.x + 4, box.y + 4, 56, 18), "GOLDEN", Ui.Gold, Color.black);
            if (!string.IsNullOrEmpty(Items.Brand(e.Props))) Tag(new Rect(box.xMax - 52, box.yMax - 22, 48, 18), Items.Brand(e.Props).ToUpperInvariant(), Color.white, Color.black);

            float y = box.yMax + 4;
            GUI.Label(new Rect(r.x, y, r.width, 22), "<b><color=" + Ui.Hex(e.Rarity) + ">" + e.Name + "</color></b>", Ui.Txt);
            y += 20;
            if (!string.IsNullOrEmpty(e.Color))
            {
                GUI.Label(new Rect(r.x, y, r.width, 18), "<size=12>Color: <color=" + Ui.Hex(Math.Max(0, e.ColorRarity)) + ">" + e.Color + "</color></size>", Ui.Dim);
                y += 17;
            }
            if (e.Shiny > 0)
            {
                GUI.Label(new Rect(r.x, y, r.width, 18), "<size=12>Shiny: <color=#F5D02A>" + Model.Shiny(e.Shiny) + "</color></size>", Ui.Dim);
                y += 17;
            }
            var est = e.Est;
            if (est.Hi > 0)
                GUI.Label(new Rect(r.x, y, r.width, 18), "<size=13><b><color=" + (est.Manual ? "#7FD3FF" : est.Hi >= 50 ? "#F5D02A" : "#5BE35B") + ">" + est.Text + "</color></b></size>", Ui.Dim);

            if (hover && ev.type == EventType.MouseDown && ev.button == 0)
            {
                selected = e;
                if (ev.clickCount >= 2) Outfits.TryOn(e);
                ev.Use();
            }
        }

        static void Tag(Rect r, string text, Color bg, Color fg)
        {
            Ui.Fill(r, bg);
            var old = GUI.contentColor; GUI.contentColor = fg;
            GUI.Label(r, text, Ui.Tag);
            GUI.contentColor = old;
        }

        void DrawDetail(Rect r)
        {
            Ui.Fill(r, Ui.Inner);
            var e = hovered ?? selected;
            if (e == null)
            {
                GUI.Label(r, "Click an item to see its details.     Double click or [" + Plugin.PreviewKey.Value + "] tries it on.", Ui.DimC);
                return;
            }
            var est = e.Est;

            // column 1: icon
            var box = new Rect(r.x + 14, r.y + 14, r.height - 28, r.height - 28);
            Ui.Fill(box, Ui.Cell); Ui.Frame(box, Ui.Rar(e.Rarity), 2);
            Ui.Icon(new Rect(box.x + 8, box.y + 8, box.width - 16, box.height - 16), e);

            // column 4 (right): actions
            const float bw = 150;
            float bx = r.xMax - bw - 14;
            bool wear = Outfits.Wearable(e.Type);
            GUI.enabled = wear;
            if (GUI.Button(new Rect(bx, r.y + 14, bw, 40), "Try on  <size=12>[" + Plugin.PreviewKey.Value + "]</size>", Ui.Btn)) Outfits.TryOn(e);
            bool eq = Model.Equipped(e);
            if (GUI.Button(new Rect(bx, r.y + 60, bw, 40), eq ? "Equipped" : "Equip", Ui.BtnGreen) && !eq) { Outfits.Equip(e); Toast("Equipped " + e.Name); }
            GUI.enabled = true;
            if (GUI.Button(new Rect(bx, r.y + 106, bw, 40), "Steam Market", Ui.BtnBlue) && e.Market != null)
                Application.OpenURL("https://steamcommunity.com/market/listings/1782210/" + Uri.EscapeDataString(e.Market));

            // column 2: identity
            float x = box.xMax + 20, colW = (bx - x - 24) * 0.52f, y = r.y + 10;
            GUI.Label(new Rect(x, y, colW, 34), "<color=" + Ui.Hex(e.Rarity) + ">" + e.Name + "</color>", Ui.Big);
            y += 36;
            GUI.Label(new Rect(x, y, colW, 20), Items.RarityNames[Filters.Clamp(e.Rarity)] + "   " + Outfits.SlotName(e.Type) +
                (Values.IsHoliday(e) ? "   <color=#F5D02A>Holiday 2021</color>" : "") + (e.Count > 1 ? "   x" + e.Count : ""), Ui.Dim);
            y += 26;
            if (!string.IsNullOrEmpty(e.Color))
            {
                Ui.Swatch(new Rect(x, y + 4, 14, 14), e.Color);
                GUI.Label(new Rect(x + 22, y, colW - 22, 22), e.Color + (e.ColorRarity >= 0 ? "   <color=" + Ui.Hex(e.ColorRarity) + ">" + Items.RarityNames[e.ColorRarity] + " color</color>" : ""), Ui.Txt);
                y += 24;
            }
            if (e.Shiny > 0)
            {
                int rank = Model.Rank(e, out int of);
                GUI.Label(new Rect(x, y, colW, 22), "Shiny <color=#F5D02A><b>" + Model.Shiny(e.Shiny) + "</b></color>   <color=#B9B9C9>#" + rank + " of " + of + "</color>", Ui.Txt);
                y += 24;
            }
            var brand = Items.Brand(e.Props);
            if (!string.IsNullOrEmpty(brand)) { GUI.Label(new Rect(x, y, colW, 22), "Brand <b>" + brand + "</b>", Ui.Txt); y += 24; }
            int same = Model.All.Count(o => o.Item != null && e.Item != null && o.Item.itemdefid == e.Item.itemdefid);
            GUI.Label(new Rect(x, y, 90, 24), "You own " + same, Ui.Dim);
            bool hol = Values.IsHoliday(e);
            if (GUI.Button(new Rect(x + 96, y, 132, 24), hol ? "<size=12>Holiday 2021: yes</size>" : "<size=12>Holiday 2021: no</size>", hol ? Ui.TabOn : Ui.Btn))
            { Values.ToggleHoliday(e.Name); Model.Apply(); Toast(hol ? e.Name + " removed from Holiday 2021" : e.Name + " marked as Holiday 2021"); }

            // column 3: value
            float vx = x + colW + 24, vw = bx - vx - 16;
            Ui.Fill(new Rect(vx - 12, r.y + 14, 1, r.height - 28), Ui.TabBar);
            GUI.Label(new Rect(vx, r.y + 8, vw, 20), est.Manual ? "YOUR PRICE" : "ESTIMATED VALUE", Ui.Head);
            GUI.Label(new Rect(vx, r.y + 28, vw, 36), "<color=" + (est.Manual ? "#7FD3FF" : "#5BE35B") + ">" + est.Text + "</color>", Ui.Big);
            GUI.Label(new Rect(vx, r.y + 64, vw, 20), "<size=12>" + string.Join(" · ", est.Why) + "</size>", Ui.Dim);
            var listing = Prices.Listing(e.Market);
            GUI.Label(new Rect(vx, r.y + 84, vw, 20), "<size=12>Steam: " + (listing ?? "loading...") + "</size>", Ui.Dim);

            if (priceFor != e) { priceFor = e; priceBox = ""; }
            float py = r.yMax - 44;
            GUI.SetNextControlName("st_price");
            priceBox = GUI.TextField(new Rect(vx, py, 96, 30), priceBox ?? "", Ui.Field);
            if (string.IsNullOrEmpty(priceBox) && GUI.GetNameOfFocusedControl() != "st_price")
                GUI.Label(new Rect(vx + 8, py, 96, 30), "80-120", Ui.Dim);
            if (GUI.Button(new Rect(vx + 102, py, 90, 30), "Set price", Ui.Btn))
            {
                var parts = (priceBox ?? "").Replace("€", "").Replace("$", "").Replace(',', '.').Split('-');
                if (double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lo))
                {
                    double hi = lo;
                    if (parts.Length > 1) double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out hi);
                    Values.SetUserPrice(e, lo, Math.Max(lo, hi)); Model.Apply(); priceBox = ""; Toast("Saved your price for " + e.Name);
                }
            }
            if (Values.HasUserPrice(e) && GUI.Button(new Rect(vx + 198, py, 64, 30), "Reset", Ui.Btn)) { Values.SetUserPrice(e, 0, 0); Model.Apply(); }
        }

        // ------------------------------------------------------------ filters sidebar
        float fy, FW; const float FP = 14;

        void Sec(string t) { fy += 8; GUI.Label(new Rect(FP, fy, FW, 18), t.ToUpperInvariant(), Ui.Head); fy += 24; }
        bool Opt(Rect r, string t, bool on) => GUI.Button(r, t, on ? Ui.TabOn : Ui.Btn);

        void DrawFilters(Rect area)
        {
            Ui.Fill(area, Ui.Inner);
            float contentH = 840 + ((colorList.Count + 1) / 2) * 32;
            var ev = Event.current;
            if (ev != null && ev.type == EventType.ScrollWheel && area.Contains(ev.mousePosition))
            { sideScroll.y = Mathf.Clamp(sideScroll.y + ev.delta.y * 30, 0, Math.Max(0, contentH - area.height)); ev.Use(); }

            sideScroll = GUI.BeginScrollView(area, sideScroll, new Rect(0, 0, area.width - 18, contentH));
            FW = area.width - 18 - FP * 2; fy = 10;
            bool ch = false;
            float hw = (FW - 6) / 2f;

            GUI.Label(new Rect(FP, fy, FW - 90, 30), "Filters", Ui.TxtB);
            if (GUI.Button(new Rect(FP + FW - 86, fy, 86, 30), "Clear", Ui.Btn)) { Filters.Reset(); searchBox = ""; ch = true; }
            fy += 36;

            Sec("Sort by");
            var modes = (SortMode[])Enum.GetValues(typeof(SortMode));
            string[] names = { "Rarity", "Shiny", "Value", "Overall", "Color rarity", "Name", "Color", "Type" };
            for (int i = 0; i < modes.Length; i++)
            {
                bool on = Filters.Sort == modes[i];
                string arrow = on ? (Filters.Descending ? "  <size=11>high-low</size>" : "  <size=11>low-high</size>") : "";
                if (Opt(new Rect(FP + (i % 2) * (hw + 6), fy + (i / 2) * 34, hw, 30), names[i] + arrow, on))
                { if (on) Filters.Descending = !Filters.Descending; else { Filters.Sort = modes[i]; Filters.Descending = true; } ch = true; }
            }
            fy += ((modes.Length + 1) / 2) * 34;
            bool g = GUI.Toggle(new Rect(FP, fy, FW, 24), Filters.Group, "  Stack duplicates");
            if (g != Filters.Group) { Filters.Group = g; ch = true; }
            fy += 30;

            Sec("Shiny");
            string[] sm = { "All", "Shiny only", "No shiny" };
            float tw = (FW - 12) / 3f;
            for (int i = 0; i < 3; i++)
                if (Opt(new Rect(FP + i * (tw + 6), fy, tw, 30), sm[i], (int)Filters.Shiny == i)) { Filters.Shiny = (ShinyMode)i; ch = true; }
            fy += 38;
            GUI.Label(new Rect(FP, fy, FW, 22), "Shiny range   <b>" + (Filters.ShinyMin / 10f).ToString("0.0", CultureInfo.InvariantCulture) +
                "</b>  to  <b>" + (Filters.ShinyMax / 10f).ToString("0.0", CultureInfo.InvariantCulture) + "</b>", Ui.Txt);
            fy += 26;
            int mn = Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(FP, fy, FW, 16), Filters.ShinyMin, 4, 10));
            fy += 20;
            int mx = Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(FP, fy, FW, 16), Filters.ShinyMax, 4, 10));
            fy += 22;
            if (mx < mn) { if (mn != Filters.ShinyMin) mx = mn; else mn = mx; }
            if (mn != Filters.ShinyMin || mx != Filters.ShinyMax) { Filters.ShinyMin = mn; Filters.ShinyMax = mx; ch = true; }

            Sec("Item rarity");
            Rarities(Filters.ItemRarity, 7, true, ref ch);
            Sec("Color rarity");
            Rarities(Filters.ColorRarity, 5, false, ref ch);

            Sec("Colors" + (Filters.Colors.Count > 0 ? "  (" + Filters.Colors.Count + ")" : ""));
            for (int i = 0; i < colorList.Count; i++)
            {
                var (name, count) = colorList[i];
                var r = new Rect(FP + (i % 2) * (hw + 6), fy + (i / 2) * 32, hw, 28);
                bool on = Filters.Colors.Contains(name);
                if (GUI.Button(r, "", on ? Ui.TabOn : Ui.Btn)) { if (on) Filters.Colors.Remove(name); else Filters.Colors.Add(name); ch = true; }
                Ui.Swatch(new Rect(r.x + 8, r.y + 7, 14, 14), name);
                GUI.Label(new Rect(r.x + 28, r.y, r.width - 32, 28), "<size=13>" + name + "  <color=#B9B9C9>" + count + "</color></size>", Ui.Txt);
            }
            fy += ((colorList.Count + 1) / 2) * 32 + 4;

            Sec("Value");
            bool pe = GUI.Toggle(new Rect(FP, fy, FW, 24), Plugin.PricesEnabled.Value, "  Load Steam listings too");
            if (pe != Plugin.PricesEnabled.Value) Plugin.PricesEnabled.Value = pe;
            fy += 28;
            GUI.Label(new Rect(FP, fy, FW, 22), "Min value   <b>" + Estimate.Money(Filters.MinPrice) + "</b>", Ui.Txt);
            fy += 26;
            double mp = Math.Round(GUI.HorizontalSlider(new Rect(FP, fy, FW, 16), (float)Filters.MinPrice, 0, 200));
            if (Math.Abs(mp - Filters.MinPrice) > 0.001) { Filters.MinPrice = mp; ch = true; }
            fy += 24;

            GUI.EndScrollView(true);
            if (ch) { searchAt = -1; Filters.Search = (searchBox ?? "").Trim(); Filters.Changed(); gridScroll = Vector2.zero; }
        }

        [UnhollowerBaseLib.Attributes.HideFromIl2Cpp] void Rarities(bool[] arr, int count, bool item, ref bool ch)
        {
            float hw = (FW - 6) / 2f;
            for (int i = 0; i < count; i++)
            {
                var r = new Rect(FP + (i % 2) * (hw + 6), fy + (i / 2) * 32, hw, 28);
                if (GUI.Button(r, "", arr[i] ? Ui.TabOn : Ui.Btn)) { arr[i] = !arr[i]; ch = true; }
                Ui.Fill(new Rect(r.x, r.y, 4, r.height), Ui.Rar(i));
                int n = item ? Model.All.Count(e => e.Rarity == i) : Model.All.Count(e => e.ColorRarity == i);
                GUI.Label(new Rect(r.x + 12, r.y, r.width - 14, 28), "<size=13><color=" + Ui.Hex(i) + ">" + Items.RarityNames[i] + "</color>  <color=#B9B9C9>" + n + "</color></size>", Ui.Txt);
            }
            fy += ((count + 1) / 2) * 32 + 2;
        }

        // ------------------------------------------------------------ outfits tab
        void DrawOutfits(Rect body)
        {
            // left: editor
            var ed = new Rect(body.x, body.y, 520, body.height);
            Ui.Fill(ed, Ui.Inner);
            float x = ed.x + 18, y = ed.y + 14, w = ed.width - 36;
            GUI.Label(new Rect(x, y, w, 30), "Outfit editor", Ui.TxtB);
            GUI.Label(new Rect(x, y + 28, w, 20), "Try items on from the Inventory tab, then save the look here.", Ui.Dim);
            y += 62;

            foreach (var t in Outfits.Order)
            {
                var slot = Outfits.Draft.Slots.TryGetValue(t, out var s) ? s : null;
                var e = Outfits.EntryOf(slot);
                var row = new Rect(x, y, w, 66);
                Ui.Fill(row, Ui.Cell);
                var ib = new Rect(row.x + 6, row.y + 6, 54, 54);
                Ui.Fill(ib, Ui.Panel);
                if (e != null) { Ui.Frame(ib, Ui.Rar(e.Rarity), 2); Ui.Icon(new Rect(ib.x + 4, ib.y + 4, 46, 46), e); }
                GUI.Label(new Rect(row.x + 72, row.y + 6, 90, 22), Outfits.SlotName(t), Ui.Dim);
                if (e != null)
                {
                    GUI.Label(new Rect(row.x + 72, row.y + 26, w - 200, 24), "<b><color=" + Ui.Hex(e.Rarity) + ">" + e.Name + "</color></b>" +
                        (e.Color != null ? "  <size=12><color=#B9B9C9>" + e.Color + "</color></size>" : "") +
                        (e.Shiny > 0 ? "  <size=12><color=#F5D02A>" + Model.Shiny(e.Shiny) + "</color></size>" : ""), Ui.Txt);
                }
                else GUI.Label(new Rect(row.x + 72, row.y + 26, w - 200, 24), "<color=#8C8CA0>Empty</color>", Ui.Txt);
                if (GUI.Button(new Rect(row.xMax - 110, row.y + 16, 100, 34), "Browse", Ui.Btn))
                { tab = 0; Filters.TypeFilter = (int)t; Filters.Changed(); gridScroll = Vector2.zero; }
                y += 72;
            }

            y += 8;
            GUI.Label(new Rect(x, y, w, 22), "Name", Ui.Head);
            y += 24;
            GUI.SetNextControlName("st_outfit");
            outfitName = GUI.TextField(new Rect(x, y, w, 40), outfitName ?? "", Ui.Field);
            if (string.IsNullOrEmpty(outfitName) && GUI.GetNameOfFocusedControl() != "st_outfit")
                GUI.Label(new Rect(x + 10, y, w, 40), "My outfit", Ui.Dim);
            y += 50;
            float bw = (w - 12) / 3f;
            if (GUI.Button(new Rect(x, y, bw, 44), "Save outfit", Ui.BtnBlue))
            { Outfits.SaveDraft(outfitName); Toast("Saved \"" + (string.IsNullOrWhiteSpace(outfitName) ? Outfits.Saved.Last().Name : outfitName.Trim()) + "\""); outfitName = ""; }
            if (GUI.Button(new Rect(x + bw + 6, y, bw, 44), "Equip now", Ui.BtnGreen)) { Outfits.Wear(Outfits.Draft); Toast("Outfit equipped"); }
            if (GUI.Button(new Rect(x + 2 * (bw + 6), y, bw, 44), "Reset", Ui.Btn)) { Outfits.StopPreview(); Outfits.ResetDraft(); }

            // right: saved outfits
            var list = new Rect(ed.xMax + 12, body.y, body.xMax - ed.xMax - 12, body.height);
            Ui.Fill(list, Ui.Inner);
            GUI.Label(new Rect(list.x + 18, list.y + 14, list.width - 36, 30), "Saved outfits  <color=#B9B9C9>" + Outfits.Saved.Count + "</color>", Ui.TxtB);
            GUI.Label(new Rect(list.x + 18, list.y + 42, list.width - 36, 20), "In a lobby press [" + Plugin.OutfitKey.Value + "] to switch outfits. Keys 1-9 work too.", Ui.Dim);
            var area = new Rect(list.x + 12, list.y + 74, list.width - 24, list.height - 86);
            DrawOutfitList(area, false);
        }

        /// List of saved outfits; used by the Outfits tab and the in-lobby quick menu.
        void DrawOutfitList(Rect area, bool compact)
        {
            float rowH = compact ? 78 : 96, gap = 8;
            float contentH = Math.Max(area.height, Outfits.Saved.Count * (rowH + gap));
            var ev = Event.current;
            if (ev != null && ev.type == EventType.ScrollWheel && area.Contains(ev.mousePosition))
            {
                ref Vector2 sc = ref (compact ? ref quickScroll : ref outfitScroll);
                sc.y = Mathf.Clamp(sc.y + ev.delta.y * 30, 0, Math.Max(0, contentH - area.height)); ev.Use();
            }
            var scroll = compact ? quickScroll : outfitScroll;
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, area.width - 18, contentH));
            if (Outfits.Saved.Count == 0)
                GUI.Label(new Rect(0, 20, area.width - 18, 30), "No outfits yet. Build one in the editor and press Save outfit.", Ui.DimC);

            Outfit remove = null, up = null, down = null;
            for (int i = 0; i < Outfits.Saved.Count; i++)
            {
                var o = Outfits.Saved[i];
                var r = new Rect(0, i * (rowH + gap), area.width - 18, rowH);
                Ui.Fill(r, Ui.Cell);
                Ui.Fill(new Rect(r.x, r.y, 4, r.height), Ui.Blue);
                string key = i < 9 ? "<color=#B9B9C9>" + (i + 1) + "</color>   " : "";
                GUI.Label(new Rect(r.x + 16, r.y + 6, r.width - 300, 26), key + "<b>" + o.Name + "</b>", Ui.Txt);

                float ix = r.x + 16, isz = compact ? 36 : 46;
                int missing = 0;
                foreach (var t in Outfits.Order)
                {
                    if (!o.Slots.TryGetValue(t, out var s)) continue;
                    var e = Outfits.EntryOf(s);
                    var ib = new Rect(ix, r.y + 34, isz, isz);
                    Ui.Fill(ib, Ui.Panel);
                    if (e != null) { Ui.Frame(ib, Ui.Rar(e.Rarity), 2); Ui.Icon(new Rect(ib.x + 3, ib.y + 3, isz - 6, isz - 6), e); }
                    else if (s.Uid != 0) missing++;
                    ix += isz + 6;
                }
                if (missing > 0) GUI.Label(new Rect(ix + 6, r.y + 34, 200, isz), "<color=#FF7070>" + missing + " item(s) missing</color>", Ui.Dim);

                float bx = r.xMax - (compact ? 120 : 290);
                if (GUI.Button(new Rect(bx, r.y + (rowH - 40) / 2, 110, 40), "Wear", Ui.BtnGreen))
                {
                    Outfits.Wear(o); Toast("Wearing " + o.Name);
                    if (compact) ToggleQuick();
                }
                if (!compact)
                {
                    if (GUI.Button(new Rect(bx + 116, r.y + 10, 80, 34), "Preview", Ui.Btn)) Outfits.Preview(o);
                    if (GUI.Button(new Rect(bx + 116, r.y + 50, 80, 34), "Edit", Ui.Btn)) { Outfits.Preview(o); outfitName = o.Name; }
                    if (GUI.Button(new Rect(bx + 202, r.y + 10, 38, 34), "Up", Ui.Btn)) up = o;
                    if (GUI.Button(new Rect(bx + 202, r.y + 50, 38, 34), "Dn", Ui.Btn)) down = o;
                    bool arm = armedDelete == o && Time.unscaledTime < armedUntil;
                    if (GUI.Button(new Rect(bx + 246, r.y + 10, 34, 74), arm ? "Del?" : "X", Ui.BtnRed))
                    {
                        if (arm) remove = o;
                        else { armedDelete = o; armedUntil = Time.unscaledTime + 3f; Toast("Click again to delete " + o.Name); }
                    }
                }
            }
            GUI.EndScrollView(true);
            if (compact) quickScroll = scroll; else outfitScroll = scroll;
            if (remove != null) { Outfits.Delete(remove); armedDelete = null; Toast("Deleted " + remove.Name); }
            if (up != null) Outfits.Move(up, -1);
            if (down != null) Outfits.Move(down, 1);
        }

        // ------------------------------------------------------------ quick menu (lobby)
        void DrawQuick(float sw)
        {
            var r = new Rect(sw / 2 - 330, 140, 660, Math.Min(800, 150 + Math.Max(1, Outfits.Saved.Count) * 86));
            Ui.Fill(r, Ui.Panel);
            var bar = new Rect(r.x + 12, r.y + 12, r.width - 24, 54);
            Ui.Fill(bar, Ui.TabBar);
            GUI.Label(new Rect(bar.x + 16, bar.y, bar.width, bar.height), "Outfits", Ui.Big);
            GUI.Label(new Rect(bar.x + 140, bar.y, bar.width - 200, bar.height), "Click or press 1-9    Esc to close", Ui.Dim);
            if (Ui.Close(new Rect(bar.xMax - 48, bar.y + 8, 38, 38))) ToggleQuick();
            DrawOutfitList(new Rect(r.x + 12, bar.yMax + 12, r.width - 24, r.height - (bar.yMax - r.y) - 24), true);
        }

        // ------------------------------------------------------------ stats tab
        void DrawStats(Rect body)
        {
            float half = (body.width - 12) / 2;
            var left = new Rect(body.x, body.y, half, body.height);
            var right = new Rect(body.x + half + 12, body.y, half, body.height);
            Ui.Fill(left, Ui.Inner); Ui.Fill(right, Ui.Inner);

            // crates
            float x = left.x + 20, y = left.y + 16, w = left.width - 40;
            GUI.Label(new Rect(x, y, w, 30), "Crates", Ui.TxtB);
            y += 40;
            var cards = new (string label, string value)[] {
                ("Opened", CrateStats.Opened.ToString()),
                ("Shiny drops", CrateStats.Shinies.ToString()),
                ("Shiny rate", CrateStats.Opened > 0 ? (100f * CrateStats.Shinies / CrateStats.Opened).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "-"),
                ("Best shiny", CrateStats.BestShiny > 0 ? Model.Shiny(CrateStats.BestShiny) : "-") };
            float cw = (w - 12) / 2;
            for (int i = 0; i < cards.Length; i++)
            {
                var r = new Rect(x + (i % 2) * (cw + 12), y + (i / 2) * 92, cw, 80);
                Ui.Fill(r, Ui.Cell);
                GUI.Label(new Rect(r.x + 16, r.y + 8, cw - 20, 22), cards[i].label, Ui.Dim);
                GUI.Label(new Rect(r.x + 16, r.y + 32, cw - 20, 40), (i > 0 ? "<color=#F5D02A>" : "") + cards[i].value + (i > 0 ? "</color>" : ""), Ui.Big);
            }
            y += 196;
            GUI.Label(new Rect(x, y, w, 22), "Drops by rarity", Ui.Head);
            y += 28;
            int total = Math.Max(1, CrateStats.Opened);
            for (int i = 0; i < 5; i++)
            {
                float frac = CrateStats.ByRarity[i] / (float)total;
                GUI.Label(new Rect(x, y, 130, 24), "<color=" + Ui.Hex(i) + ">" + Items.RarityNames[i] + "</color>", Ui.Txt);
                Ui.Fill(new Rect(x + 130, y + 7, w - 210, 10), Ui.Cell);
                Ui.Fill(new Rect(x + 130, y + 7, (w - 210) * frac, 10), Ui.Rar(i));
                GUI.Label(new Rect(x + w - 70, y, 70, 24), CrateStats.ByRarity[i].ToString(), Ui.Txt);
                y += 30;
            }
            y += 10;
            GUI.Label(new Rect(x, y, w, 22), "Latest crates", Ui.Head);
            y += 28;
            if (CrateStats.Recent.Count == 0) GUI.Label(new Rect(x, y, w, 24), "Open a crate and it will show up here.", Ui.Dim);
            foreach (var row in CrateStats.Recent.Take(8))
            {
                var p = row.Split(';');
                string shinyTxt = "";
                if (p.Length > 3 && p[3].Length > 0 && float.TryParse(p[3].TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                    shinyTxt = "   <color=#F5D02A>" + (pct / 100f).ToString("0.0", CultureInfo.InvariantCulture) + "</color>";
                GUI.Label(new Rect(x, y, w, 24), "<color=#8C8CA0>" + (p.Length > 0 ? p[0] : "") + "</color>   " + (p.Length > 1 ? p[1] : row) + shinyTxt, Ui.Txt);
                y += 26;
            }

            // collection
            x = right.x + 20; y = right.y + 16; w = right.width - 40;
            GUI.Label(new Rect(x, y, w - 300, 30), "Collection", Ui.TxtB);
            if (GUI.Button(new Rect(x + w - 290, y, 140, 30), "Reload rules", Ui.Btn)) { Values.Load(); Model.Apply(); Toast("Value rules reloaded"); }
            if (GUI.Button(new Rect(x + w - 144, y, 144, 30), "Open rules file", Ui.Btn)) Application.OpenURL("file:///" + Path.Combine(Plugin.DataDir, "value_rules.txt").Replace('\\', '/'));
            y += 40;
            var vr = new Rect(x, y, w, 70);
            Ui.Fill(vr, Ui.Cell);
            GUI.Label(new Rect(vr.x + 16, vr.y + 6, w, 22), "Estimated inventory value", Ui.Dim);
            GUI.Label(new Rect(vr.x + 16, vr.y + 26, w, 40), "<color=#5BE35B>" + Estimate.Money(Model.TotalValue) + "</color>", Ui.Big);
            var top3 = Model.All.OrderByDescending(e => e.Value).Take(3).Select(e => e.Name + " " + e.Est.Text);
            GUI.Label(new Rect(vr.x + 220, vr.y + 6, w - 236, 58), "<size=12>" + string.Join("\n", top3) + "</size>", Ui.Dim);
            y += 82;
            var shinies = Model.All.Where(e => e.Shiny > 0).ToList();
            GUI.Label(new Rect(x, y, w, 22), "Shiny items by value  <color=#B9B9C9>" + shinies.Count + "</color>", Ui.Head);
            y += 30;
            float bh = 90; int nb = 7; float bw = (w - (nb - 1) * 10) / nb;
            int[] buckets = new int[nb];
            foreach (var e in shinies) buckets[Math.Max(0, Math.Min(nb - 1, Mathf.RoundToInt(e.Shiny * 10) - 4))]++;
            int max = Math.Max(1, buckets.Max());
            for (int i = 0; i < nb; i++)
            {
                float hgt = bh * buckets[i] / max;
                Ui.Fill(new Rect(x + i * (bw + 10), y + bh - hgt, bw, hgt), Color.Lerp(new Color(0.55f, 0.45f, 0.15f), Ui.Gold, i / (float)(nb - 1)));
                GUI.Label(new Rect(x + i * (bw + 10), y + bh - hgt - 22, bw, 20), buckets[i].ToString(), Ui.DimC);
                GUI.Label(new Rect(x + i * (bw + 10), y + bh + 4, bw, 20), ((i + 4) / 10f).ToString("0.0", CultureInfo.InvariantCulture), Ui.DimC);
            }
            y += bh + 40;
            GUI.Label(new Rect(x, y, w, 22), "Most valuable", Ui.Head);
            y += 28;
            foreach (var e in Model.All.OrderByDescending(e => e.Value).Take(5))
            {
                var r = new Rect(x, y, w, 42);
                Ui.Fill(r, Ui.Cell); Ui.Fill(new Rect(r.x, r.y, 4, r.height), Ui.Rar(e.Rarity));
                Ui.Icon(new Rect(r.x + 12, r.y + 4, 34, 34), e);
                GUI.Label(new Rect(r.x + 56, r.y, w - 150, 42), "<b><color=" + Ui.Hex(e.Rarity) + ">" + e.Name + "</color></b>  <color=#B9B9C9>" + e.Color + "</color>", Ui.Txt);
                GUI.Label(new Rect(r.xMax - 150, r.y, 140, 42), (e.Shiny > 0 ? "<color=#F5D02A>" + Model.Shiny(e.Shiny) + "</color>  " : "") + "<color=#5BE35B><b>" + e.Est.Text + "</b></color>", Ui.Txt);
                y += 48;
            }
            y += 12;
            GUI.Label(new Rect(x, y, w, 22), "Items by rarity", Ui.Head);
            y += 28;
            for (int i = 0; i < 7; i++)
            {
                int n = Model.All.Count(e => e.Rarity == i);
                if (n == 0) continue;
                float frac = n / (float)Math.Max(1, Model.All.Count);
                GUI.Label(new Rect(x, y, 130, 24), "<color=" + Ui.Hex(i) + ">" + Items.RarityNames[i] + "</color>", Ui.Txt);
                Ui.Fill(new Rect(x + 130, y + 7, w - 210, 10), Ui.Cell);
                Ui.Fill(new Rect(x + 130, y + 7, Math.Max(2, (w - 210) * frac), 10), Ui.Rar(i));
                GUI.Label(new Rect(x + w - 70, y, 70, 24), n.ToString(), Ui.Txt);
                y += 30;
            }
        }
    }
}


namespace ShinyTools
{
    // ------------------------------------------------------------------ drip inspector (what other players wear)
    internal class Drip
    {
        public ulong Id;
        public string Name = "?";
        public bool Me;
        public bool Known;              // the game already received this player's items
        public readonly List<Entry> Pieces = new List<Entry>();
        public double Lo, Hi;
        public float BestShiny = -1;
        public int Shinies;
        public double Mid => (Lo + Hi) / 2;
        public string Text => new Estimate { Lo = Lo, Hi = Hi }.Text;
    }

    internal static class Drips
    {
        public static List<Drip> Lobby = new List<Drip>();
        public static bool InLobby;

        public static ulong MyId { get { try { return SteamworksNative.SteamUser.GetSteamID().m_SteamID; } catch { return 0; } } }

        /// Everyone in the lobby, best drip first.
        public static void Refresh()
        {
            var ids = new List<ulong>();
            InLobby = false;
            try
            {
                var sm = SteamMgr.Instance;
                if (sm != null && sm.currentLobby.m_SteamID != 0)
                {
                    int n = SteamworksNative.SteamMatchmaking.GetNumLobbyMembers(sm.currentLobby);
                    for (int i = 0; i < n; i++)
                    {
                        ulong id = SteamworksNative.SteamMatchmaking.GetLobbyMemberByIndex(sm.currentLobby, i).m_SteamID;
                        if (id != 0 && !ids.Contains(id)) ids.Add(id);
                    }
                    InLobby = n > 0;
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("drip lobby: " + e.Message); }
            ulong me = MyId;
            if (me != 0 && !ids.Contains(me)) ids.Add(me);
            Lobby = ids.Select(Of).OrderByDescending(d => d.Mid).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static Drip Of(ulong id)
        {
            var d = new Drip { Id = id, Me = id == MyId, Name = NameOf(id) };
            try
            {
                UnhollowerBaseLib.Il2CppReferenceArray<InvItem> items = null;
                if (d.Me) items = CosmeticsMgr.Instance?.GetDrip();
                else
                {
                    var all = InvMgr.otherPlayerInventories;
                    if (all != null && all.ContainsKey(id)) items = all[id]?.field_Public_ArrayOf_ObjectNPublicIComparableStDi2InStStUnique_0;
                }
                if (items == null) return d;
                d.Known = true;
                for (int i = 0; i < items.Length; i++)
                {
                    var it = items[i];
                    if (it == null) continue;
                    var def = Items.Def(it);
                    if (def == null || !Outfits.Wearable(def.type) || d.Pieces.Any(p => p.Type == def.type)) continue;
                    var e = Model.Make(def, it.field_Public_Dictionary_2_String_String_0, it);
                    d.Pieces.Add(e);
                    d.Lo += e.Est.Lo; d.Hi += e.Est.Hi;
                    if (e.Shiny > 0) { d.Shinies++; d.BestShiny = Math.Max(d.BestShiny, e.Shiny); }
                }
                d.Pieces.Sort((a, b) => Array.IndexOf(Outfits.Order, a.Type).CompareTo(Array.IndexOf(Outfits.Order, b.Type)));
            }
            catch (Exception e) { Plugin.L.LogWarning("drip of " + id + ": " + e.Message); }
            return d;
        }

        static string NameOf(ulong id)
        {
            string n = null;
            try { n = SteamworksNative.SteamFriends.GetFriendPersonaName(new SteamworksNative.CSteamID(id)); } catch { }
            return string.IsNullOrEmpty(n) ? id.ToString(CultureInfo.InvariantCulture) : n;
        }

        /// Plain text summary, ready to paste in Discord or the Steam chat.
        public static string Summary(Drip d)
        {
            var sb = new StringBuilder();
            sb.Append(d.Name).Append(" - est. ").Append(d.Text);
            foreach (var e in d.Pieces) sb.Append("\r\n").Append(Outfits.SlotName(e.Type)).Append(": ").Append(e.Market).Append(" - ").Append(e.Est.Text);
            return sb.ToString();
        }
    }

    public class DripBehaviour : MonoBehaviour
    {
        public DripBehaviour(IntPtr ptr) : base(ptr) { }

        internal static bool PanelOpen;
        static ulong cardFor;           // player clicked in the game's own player list
        static bool cardLeft;
        static ulong selected;
        static Drip card;
        static float nextRefresh, copiedUntil;
        static Rect cardRect;
        static Vector2 scroll;
        static Behaviour blocked;
        static CursorLockMode oldLock; static bool oldVisible;

        const float RowH = 74, PieceH = 70;

        /// Called when the game opens its mute / kick window for a player.
        internal static void Inspect(ulong id, Vector3 at)
        {
            if (id == 0) return;
            Model.Rebuild();
            cardFor = id;
            cardLeft = at.x > Screen.width / 2f;
            card = Drips.Of(id);
            nextRefresh = Time.unscaledTime + 1.5f;
        }

        static bool ListOpen()
        {
            try { var l = PlayerList.Instance; if (l != null && l.parent != null && l.parent.activeInHierarchy) return true; } catch { }
            try { var w = PlayerWindow.Instance; if (w != null && w.window != null && w.window.gameObject.activeInHierarchy) return true; } catch { }
            return false;
        }

        internal static void Toggle()
        {
            PanelOpen = !PanelOpen;
            try
            {
                if (PanelOpen)
                {
                    cardFor = 0; card = null; scroll = Vector2.zero;
                    Model.Rebuild(true);
                    Drips.Refresh();
                    selected = Drips.Lobby.Count > 0 ? Drips.Lobby[0].Id : 0;
                    nextRefresh = Time.unscaledTime + 1.5f;
                    oldLock = Cursor.lockState; oldVisible = Cursor.visible;
                }
                else { Cursor.lockState = oldLock; Cursor.visible = oldVisible; }
            }
            catch (Exception e) { Plugin.L.LogWarning("drip toggle: " + e.Message); }
        }

        /// While the mouse is on our UI the game's own buttons under it must not get the click.
        static void Block(bool on)
        {
            try
            {
                if (on && blocked == null)
                {
                    var es = UnityEngine.EventSystems.EventSystem.current;
                    if (es != null) { blocked = es; es.enabled = false; }
                }
                else if (!on && blocked != null) { blocked.enabled = true; blocked = null; }
            }
            catch { blocked = null; }
        }

        public void Update()
        {
            try
            {
                bool typing = GUIUtility.keyboardControl != 0;
                if (!typing && !ShinyBehaviour.Busy && Input.GetKeyDown(Plugin.DripKey.Value)) Toggle();
                if (PanelOpen)
                {
                    if (Input.GetKeyDown(KeyCode.Escape)) Toggle();
                    else { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
                }
                if (cardFor != 0 && !ListOpen()) { cardFor = 0; card = null; }

                bool over = PanelOpen;
                if (!over && card != null)
                {
                    float s = Screen.height / 1080f;
                    var m = Input.mousePosition;
                    over = cardRect.Contains(new Vector2(m.x / s, (Screen.height - m.y) / s));
                }
                Block(over);

                if ((PanelOpen || cardFor != 0) && Time.unscaledTime >= nextRefresh)
                {
                    nextRefresh = Time.unscaledTime + 1.5f;
                    if (PanelOpen) Drips.Refresh();
                    if (cardFor != 0) card = Drips.Of(cardFor);
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("drip: " + e.Message); PanelOpen = false; cardFor = 0; card = null; Block(false); }
        }

        public void OnGUI()
        {
            if (!PanelOpen && card == null) return;
            try
            {
                Ui.Init();
                float s = Screen.height / 1080f;
                var oldM = GUI.matrix;
                GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1));
                float sw = Screen.width / s;
                if (PanelOpen) DrawPanel(sw);
                else
                {
                    float h = CardHeight(card);
                    cardRect = new Rect(cardLeft ? 20 : sw - 460, Mathf.Max(24, 540 - h / 2), 440, h);
                    Ui.Fill(cardRect, Ui.Panel);
                    DrawCard(new Rect(cardRect.x + 10, cardRect.y + 10, cardRect.width - 20, cardRect.height - 20), card, true);
                }
                GUI.matrix = oldM;
            }
            catch (Exception e) { Plugin.L.LogWarning("drip gui: " + e); if (PanelOpen) Toggle(); cardFor = 0; card = null; }
        }

        /// Player names can contain rich text tags; show them as typed.
        static string Safe(string n) => (n ?? "?").Replace("<", "\u2039").Replace(">", "\u203A");

        [UnhollowerBaseLib.Attributes.HideFromIl2Cpp]
        static float CardHeight(Drip d) => 20 + 98 + Math.Max(1, d.Pieces.Count) * (PieceH + 6) + 56;

        void DrawPanel(float sw)
        {
            var win = new Rect(sw / 2 - 560, 130, 1120, 820);
            Ui.Fill(win, Ui.Panel);
            var bar = new Rect(win.x + 12, win.y + 12, win.width - 24, 58);
            Ui.Fill(bar, Ui.TabBar);
            GUI.Label(new Rect(bar.x + 18, bar.y, 260, bar.height), "Drip Inspector", Ui.Big);
            string info = Drips.InLobby
                ? "<b>" + Drips.Lobby.Count + "</b> player" + (Drips.Lobby.Count == 1 ? "" : "s") + "    lobby drip <color=#5BE35B><b>" + Estimate.Money(Drips.Lobby.Sum(d => d.Mid)) + "</b></color>"
                : "Join a lobby to see what everyone is wearing";
            GUI.Label(new Rect(bar.x + 290, bar.y, 480, bar.height), info, Ui.Txt);
            GUI.Label(new Rect(bar.xMax - 270, bar.y, 200, bar.height), "[" + Plugin.DripKey.Value + "] or Esc to close", Ui.Dim);
            if (Ui.Close(new Rect(bar.xMax - 50, bar.y + 9, 40, 40))) { Toggle(); return; }

            // players, most valuable drip first
            var list = new Rect(win.x + 12, bar.yMax + 12, 600, win.yMax - bar.yMax - 24);
            Ui.Fill(list, Ui.Inner);
            var area = new Rect(list.x + 10, list.y + 10, list.width - 20, list.height - 20);
            float contentH = Math.Max(area.height, Drips.Lobby.Count * (RowH + 6));
            var ev = Event.current;
            if (ev.type == EventType.ScrollWheel && area.Contains(ev.mousePosition))
            { scroll.y = Mathf.Clamp(scroll.y + ev.delta.y * 30, 0, contentH - area.height); ev.Use(); }
            bool inside = area.Contains(ev.mousePosition);
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, area.width - 18, contentH));
            for (int i = 0; i < Drips.Lobby.Count; i++)
            {
                var r = new Rect(0, i * (RowH + 6), area.width - 18, RowH);
                if (r.yMax < scroll.y || r.y > scroll.y + area.height) continue;
                DrawRow(r, i, Drips.Lobby[i], inside);
            }
            GUI.EndScrollView(true);

            var right = new Rect(list.xMax + 12, list.y, win.xMax - list.xMax - 24, list.height);
            Ui.Fill(right, Ui.Inner);
            var sel = Drips.Lobby.FirstOrDefault(d => d.Id == selected) ?? Drips.Lobby.FirstOrDefault();
            if (sel != null) DrawCard(right, sel, false);
        }

        [UnhollowerBaseLib.Attributes.HideFromIl2Cpp]
        void DrawRow(Rect r, int i, Drip d, bool inside)
        {
            var ev = Event.current;
            bool hover = inside && r.Contains(ev.mousePosition), sel = d.Id == selected;
            Ui.Fill(r, hover || sel ? Ui.CellHi : Ui.Cell);
            Ui.Fill(new Rect(r.x, r.y, 4, r.height), sel ? Ui.Gold : Ui.Blue);
            GUI.Label(new Rect(r.x + 14, r.y, 34, r.height), "#" + (i + 1), Ui.Dim);
            GUI.Label(new Rect(r.x + 52, r.y + 8, 210, 28), "<b>" + Safe(d.Name) + "</b>", Ui.Txt);
            GUI.Label(new Rect(r.x + 52, r.y + 36, 210, 26), (d.Me ? "<color=#7FD3FF>You</color>   " : "") +
                (!d.Known ? "waiting for items..." : d.Shinies > 0 ? d.Shinies + " shiny, best <color=#F5D02A>" + Model.Shiny(d.BestShiny) + "</color>" : "no shinies"), Ui.Dim);
            float x = r.x + 262;
            foreach (var e in d.Pieces)
            {
                var b = new Rect(x, r.y + 18, 34, 38);
                Ui.Fill(b, Ui.Panel); Ui.Frame(b, Ui.Rar(e.Rarity), 2);
                Ui.Icon(new Rect(b.x + 3, b.y + 3, b.width - 6, b.height - 6), e);
                x += 38;
            }
            GUI.Label(new Rect(r.xMax - 70, r.y, 62, r.height), "<color=" + (d.Mid >= 50 ? "#F5D02A" : "#5BE35B") + "><b>" + (d.Known ? Estimate.Money(d.Mid) : "-") + "</b></color>", Ui.TxtC);
            if (hover && ev.type == EventType.MouseDown && ev.button == 0) { selected = d.Id; ev.Use(); }
        }

        /// One player: total on top, then every piece with its shiny and value.
        [UnhollowerBaseLib.Attributes.HideFromIl2Cpp]
        void DrawCard(Rect r, Drip d, bool closable)
        {
            float x = r.x + 14, w = r.width - 28, y = r.y + 8;
            GUI.Label(new Rect(x, y, w - (closable ? 50 : 0), 36), Safe(d.Name), Ui.Big);
            if (closable && Ui.Close(new Rect(r.xMax - 40, r.y, 40, 40))) { cardFor = 0; card = null; return; }
            y += 38;
            GUI.Label(new Rect(x, y, w, 18), "ESTIMATED DRIP VALUE", Ui.Head);
            y += 18;
            GUI.Label(new Rect(x, y, w * 0.62f, 30), "<size=22><b><color=#5BE35B>" + (d.Known ? d.Text : "-") + "</color></b></size>", Ui.Txt);
            GUI.Label(new Rect(x + w * 0.62f, y, w * 0.38f, 30), d.Shinies > 0 ? d.Shinies + " shiny, best <color=#F5D02A>" + Model.Shiny(d.BestShiny) + "</color>" : "", Ui.Dim);
            y += 36;

            if (d.Pieces.Count == 0)
                GUI.Label(new Rect(x, y, w, PieceH), d.Known ? "Only default clothes" : "The game hasn't received this player's items yet", Ui.DimC);
            foreach (var e in d.Pieces)
            {
                var p = new Rect(x, y, w, PieceH);
                Ui.Fill(p, Ui.Cell);
                var b = new Rect(p.x + 8, p.y + 8, PieceH - 16, PieceH - 16);
                Ui.Fill(b, Ui.Panel); Ui.Frame(b, Ui.Rar(e.Rarity), 2);
                Ui.Icon(new Rect(b.x + 4, b.y + 4, b.width - 8, b.height - 8), e);
                float tx = b.xMax + 12, tw = p.xMax - tx - 118;
                GUI.Label(new Rect(tx, p.y + 4, tw, 22), "<b><color=" + Ui.Hex(e.Rarity) + ">" + e.Name + "</color></b>", Ui.Txt);
                float cx = tx;
                if (!string.IsNullOrEmpty(e.Color)) { Ui.Swatch(new Rect(tx, p.y + 29, 12, 12), e.Color); cx += 18; }
                GUI.Label(new Rect(cx, p.y + 25, tw, 20), (e.Color ?? Outfits.SlotName(e.Type)) + (e.Shiny > 0 ? "   shiny <color=#F5D02A><b>" + Model.Shiny(e.Shiny) + "</b></color>" : ""), Ui.Dim);
                int own = d.Me ? 0 : Model.All.Count(o => o.Item != null && o.Item.itemdefid == e.Item.itemdefid);
                string note = e.Shiny > 0 && Values.IsHoliday(e) ? "<color=#F5D02A>Holiday 2021</color>" : "";
                if (own > 0) note += (note.Length > 0 ? "   " : "") + "you own " + own;
                GUI.Label(new Rect(tx, p.y + 45, tw, 20), "<size=12>" + note + "</size>", Ui.Dim);
                GUI.Label(new Rect(p.xMax - 122, p.y, 118, p.height), "<b><color=" + (e.Est.Manual ? "#7FD3FF" : e.Est.Hi >= 50 ? "#F5D02A" : "#5BE35B") + ">" + e.Est.Text + "</color></b>", Ui.TxtC);
                y += PieceH + 6;
            }

            float bw = (w - 16) / 3, by = r.yMax - 48;
            if (GUI.Button(new Rect(x, by, bw, 38), "Inventory", Ui.BtnBlue)) OpenWeb("https://steamcommunity.com/profiles/" + d.Id.ToString(CultureInfo.InvariantCulture) + "/inventory/#1782210");
            if (GUI.Button(new Rect(x + bw + 8, by, bw, 38), "Profile", Ui.Btn)) OpenWeb("https://steamcommunity.com/profiles/" + d.Id.ToString(CultureInfo.InvariantCulture));
            if (GUI.Button(new Rect(x + 2 * (bw + 8), by, bw, 38), Time.unscaledTime < copiedUntil ? "Copied" : "Copy", Ui.Btn))
            { GUIUtility.systemCopyBuffer = Drips.Summary(d); copiedUntil = Time.unscaledTime + 1.5f; }
        }

        static void OpenWeb(string url)
        {
            try
            {
                if (SteamworksNative.SteamUtils.IsOverlayEnabled())
                { SteamworksNative.SteamFriends.ActivateGameOverlayToWebPage(url, SteamworksNative.EActivateGameOverlayToWebPageMode.k_EActivateGameOverlayToWebPageMode_Default); return; }
            }
            catch { }
            Application.OpenURL(url);
        }
    }
}
