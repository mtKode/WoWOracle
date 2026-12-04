using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WowCompanion.Core.Calc;

namespace WowCompanion.Desktop;

/// <summary>A row of the sim's summary: one number over 6 s, 15 s, 1 min and 3 min.</summary>
public sealed record SimSummaryRow(string Label, string Burst, string Short, string Minute, string Long);

/// <summary>A spell in the sim: what a cast does, and its part over 15 s and 1 min.</summary>
public sealed record SimSpellRow(string Name, string PerCast, string PerSecond, string Casts, string Amount, string Share, string Tip);

/// <summary>A spell the sim can use; untick to leave it out (saved per class, damage and healing apart).</summary>
public sealed partial class SimToggle(string name, string detail, bool isOn, Action changed) : ObservableObject
{
    public string Name { get; } = name;
    public string Detail { get; } = detail;
    [ObservableProperty] private bool _isOn = isOn;
    partial void OnIsOnChanged(bool value) => changed();
}

/// <summary>
/// Calculator page, "Sim": potential damage (or healing) of the calculator's character over 6 seconds (burst), 15
/// seconds, a minute and three minutes, from the spell data (best ranks, coefficients, cast times, cooldowns) and the
/// calculator's prices. Not what a real fight gives: Fights shows that, and where the calculator's numbers are off.
/// </summary>
public partial class MainViewModel
{
    private static readonly double[] SimLengths = [6, 15, 60, 180];

    /// <summary>The Calculator page shows the sim.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowCalcMain), nameof(ShowCalcCharacter))] private bool _showCalcSim;
    /// <summary>Calculator and Sim share the character picks at the top.</summary>
    public bool ShowCalcCharacter => !ShowCalcFights;

    [ObservableProperty] private bool _simHealing;
    public bool SimDamage
    {
        get => !SimHealing;
        set { if (value) SimHealing = false; }
    }
    /// <summary>Count mana: off, every cast is affordable (potential); on, casts wait for mana.</summary>
    [ObservableProperty] private bool _simLimitMana;
    [ObservableProperty] private string _simTitle = "";
    [ObservableProperty] private string _simOpening = "";

    public ObservableCollection<SimSummaryRow> SimSummary { get; } = [];
    public ObservableCollection<SimSpellRow> SimSpells { get; } = [];
    public ObservableCollection<SimToggle> SimToggles { get; } = [];
    public ObservableCollection<string> SimNotes { get; } = [];
    private bool _loadingSimToggles;

    partial void OnShowCalcSimChanged(bool value)
    {
        if (value) RunSim();
    }

    partial void OnSimHealingChanged(bool value)
    {
        OnPropertyChanged(nameof(SimDamage));
        RunSim();
    }

    partial void OnSimLimitManaChanged(bool value) => RunSim();

    private string SimSettingKey(int classId) => $"sim:{classId}:{(SimHealing ? "heal" : "damage")}";

    /// <summary>Spells turned off, and conditional ones (below 20% health, Undead) turned on, for this class and mode.</summary>
    private (HashSet<string> Off, HashSet<string> On) SimChoices(int classId)
    {
        HashSet<string> off = [], on = [];
        foreach (var part in (_gearSets.GetSetting(SimSettingKey(classId)) ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("off:", StringComparison.Ordinal)) off.Add(part[4..]);
            else if (part.StartsWith("on:", StringComparison.Ordinal)) on.Add(part[3..]);
        }
        return (off, on);
    }

    private void SimToggled()
    {
        if (_loadingSimToggles || CalcClass is not { } cls) return;
        var (_, wasOn) = SimChoices(cls.Id);
        var parts = SimToggles.Where(t => !t.IsOn).Select(t => "off:" + t.Name)
            .Concat(SimToggles.Where(t => t.IsOn && (wasOn.Contains(t.Name) || t.Detail.StartsWith("only ", StringComparison.Ordinal)
                                                     || t.Detail.Contains("spellbook", StringComparison.Ordinal)))
                .Select(t => "on:" + t.Name));
        _gearSets.SetSetting(SimSettingKey(cls.Id), string.Join("|", parts));
        RunSim();
    }

    /// <summary>White damage per second: both hands (or the ranged weapon for hunters), crits and misses in.</summary>
    private (double PerSecond, string Source) SimWhite(int classId) =>
        _sheet is null ? (0, "") : SimWhite(classId, _sheet, _calcMainHand, _calcOffHand, _calcRanged);

    private (double PerSecond, string Source) SimWhite(int classId, CharacterSheet sheet, GearItem? mainHand, GearItem? offHand, GearItem? rangedWeapon)
    {
        if (SimHealing) return (0, "");
        var weapons = classId == 3
            ? new[] { (rangedWeapon, false, true) }
            : new[] { (mainHand, false, false), (offHand, true, false) };
        var dual = mainHand is { IsWeapon: true } && offHand is { IsWeapon: true };
        double perSecond = 0;
        var names = new List<string>();
        foreach (var (weapon, isOff, ranged) in weapons)
        {
            if (weapon is not { IsWeapon: true }) continue;
            perSecond += WeaponEngine.Swing(weapon, sheet, isOff, ranged, dual, TargetLevelDiff).Expected / (weapon.DelayMs / 1000.0);
            names.Add(weapon.Name);
        }
        return (perSecond, string.Join(" + ", names));
    }

    /// <summary>Your spellbook from the addon (0.14.4+) for this class, or null when it isn't synced.</summary>
    private List<int>? KnownSpellIds(int classId)
    {
        var ids = (_gearSets.GetSetting($"known:{classId}") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => int.TryParse(x, out var id) ? id : 0).Where(id => id > 0).ToList();
        return ids.Count > 0 ? ids : null;
    }

    private void RunSim()
    {
        if (!ShowCalcSim) return;
        SimSummary.Clear();
        SimSpells.Clear();
        SimNotes.Clear();
        SimOpening = "";
        if (_calcData is null || _sheet is null || CalcClass is not { } cls)
        {
            SimTitle = "Pick a class and race.";
            RunSimCompare();
            return;
        }
        try
        {
            RunSimCore(cls.Id);
        }
        catch (Exception ex)
        {
            SimNotes.Add("Couldn't run the sim: " + ex.Message);
            Log("Sim failed: " + ex, "warn");
        }
        RunSimCompare();
    }

    private void RunSimCore(int classId)
    {
        var inv = CultureInfo.InvariantCulture;
        var sheet = _sheet!;
        var (off, on) = SimChoices(classId);
        var known = KnownSpellIds(classId);
        var (spells, skipped) = SimEngine.Build(_calcData!, classId, CalcLevel, sheet, _talentSpells, TargetLevelDiff,
            _calcMainHand, _calcRanged, SimHealing, off, on, known);
        var (white, whiteSource) = SimWhite(classId);
        var mp5 = sheet.Totals[Stat.Mp5];

        // The spells to tick: in the rotation, or left out by choice (turned off, or for a target you may not have).
        _loadingSimToggles = true;
        SimToggles.Clear();
        foreach (var s in spells.OrderByDescending(s => s.PerBusySecond))
            SimToggles.Add(new SimToggle(s.Name, s.Source, true, SimToggled));
        foreach (var s in skipped.Where(s => s.ByChoice))
            SimToggles.Add(new SimToggle(s.Name, s.Reason, false, SimToggled));
        _loadingSimToggles = false;

        var runs = SimLengths.Select(seconds => SimEngine.Run(spells, white, seconds, sheet.Mana, mp5, SimLimitMana)).ToList();
        var what = SimHealing ? "Healing" : "Damage";
        SimTitle = $"Potential {what.ToLowerInvariant()}: {CalcRace?.Name} {CalcClass?.Name}, level {CalcLevel}" +
                   (SimHealing ? "" : $", target {TargetOptions[TargetLevelDiff].ToLowerInvariant()}");

        string N(double v) => Math.Round(v).ToString("N0", inv);
        SimSummary.Add(new SimSummaryRow("", "Burst (6 s)", "15 s", "1 min", "3 min"));
        string Col(Func<SimRun, string> f, int i) => f(runs[i]);
        SimSummaryRow Row(string label, Func<SimRun, string> f) => new(label, Col(f, 0), Col(f, 1), Col(f, 2), Col(f, 3));
        SimSummary.Add(Row(what, r => N(r.Total)));
        SimSummary.Add(Row("Per second", r => r.PerSecond.ToString("N1", inv)));
        if (sheet.Mana > 0)
        {
            SimSummary.Add(Row("Mana used", r => N(r.ManaUsed)));
            SimSummary.Add(Row(SimLimitMana ? "Out of mana at" : "Would run out at", r => r.OutOfManaAt is { } t ? $"{t.ToString("0", inv)} s" : "—"));
        }

        // Per spell: over 1 minute (casts at 15 s next to it).
        var minute = runs[2];
        var quarter = runs[1];
        foreach (var total in minute.BySpell)
        {
            var spell = spells.FirstOrDefault(s => s.Name == total.Name);
            var casts15 = quarter.BySpell.FirstOrDefault(b => b.Name == total.Name)?.Casts ?? 0;
            var share = minute.Total > 0 ? (total.Amount / minute.Total * 100).ToString("0", inv) + "%" : "";
            if (spell is null)
            {
                SimSpells.Add(new SimSpellRow(total.Name, "", (total.Amount / minute.Seconds).ToString("N1", inv), "", N(total.Amount), share,
                    $"White hits with {whiteSource}, crits, glancing blows and misses in, running the whole time."));
                continue;
            }
            var tip = $"{spell.Name} ({spell.Source}): {N(spell.Amount)} a cast" +
                      (spell.CastMs > 0 ? $", {(spell.CastMs / 1000).ToString("0.##", inv)} s cast" : ", instant") +
                      (spell.CooldownMs > 0 ? $", {(spell.CooldownMs / 1000).ToString("0.##", inv)} s cooldown" : "") +
                      (spell.SpreadMs > 0 ? $", lands over {(spell.SpreadMs / 1000).ToString("0.##", inv)} s" : "") +
                      (spell.Cost > 0 ? $", {N(spell.Cost)} mana" : "") +
                      (spell.BusyMs <= 0 ? ", off the global cooldown" : "") + ".";
            SimSpells.Add(new SimSpellRow(spell.Name, N(spell.Amount), spell.PerBusySecond.ToString("N1", inv),
                $"{casts15} / {total.Casts}", N(total.Amount), share, tip));
        }

        SimOpening = string.Join("  ·  ", quarter.Casts.Select(c => $"{c.T.ToString("0.0", inv)} {c.Name}"));
        if (spells.Count == 0)
            SimNotes.Add(SimHealing ? "No heals to cast at this level." : "No damage spells to cast at this level.");
        var left = skipped.Where(s => !s.ByChoice).ToList();
        if (left.Count > 0)
            SimNotes.Add("Not in it: " + string.Join("; ", left.Select(s => $"{s.Name} ({s.Reason})")) + ".");
        SimNotes.Add("Each moment it casts the ready spell that does the most per second it keeps you busy; spells with a cooldown " +
                     "go as soon as they're back. No movement, travel time, procs or target health: what the character could do.");
        if (!SimLimitMana && sheet.Mana > 0)
            SimNotes.Add("Mana isn't counted (tick Count mana to make casts wait for it): \"Would run out at\" is when you'd be empty, with mana per 5 back.");
        if (!SimHealing && classId == 2)
            SimNotes.Add(_calcMainHand is { IsWeapon: true }
                ? "Seals are cast for their holy damage on your hits (one at a time, every 30 s); a judgement goes off only while its seal is on, and they share Judgement's cooldown. Seal of Command at 7 procs a minute (assumed)."
                : "Pick gear with a main-hand weapon for your seals' damage on hit and white hits.");
        SimNotes.Add(known is null
            ? "Your spellbook isn't synced for this class yet (addon 0.14.4+, log in and /osync): untick spells you don't have."
            : "Spells not in your spellbook (synced from the game) start unticked.");
        SimNotes.Add("To see where these numbers are off, compare with your recorded fights (Fights).");
    }
}
