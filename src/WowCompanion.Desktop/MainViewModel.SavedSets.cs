using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WowCompanion.Desktop;

/// <summary>A saved gear set or talent set in the Saved sets list.</summary>
public sealed record SavedSetRow(string Kind, int Id, int ClassId, string Name, string Detail)
{
    public bool IsGear => Kind == "Gear";
}

/// <summary>
/// Gear page, "Saved sets": every gear set and every class's talent sets in one list, to clear out old ones (character
/// imports leave a gear set and a talent set named after the character).
/// </summary>
public partial class MainViewModel
{
    [ObservableProperty] private bool _isSavedSetsOpen;
    /// <summary>Deleting a gear set also deletes talent sets with the same name (what an import made with it).</summary>
    [ObservableProperty] private bool _deleteMatchingTalents = true;
    public ObservableCollection<SavedSetRow> SavedSets { get; } = [];

    [RelayCommand]
    private void ToggleSavedSets()
    {
        IsSavedSetsOpen = !IsSavedSetsOpen;
        if (IsSavedSetsOpen) RefreshSavedSets();
    }

    private void RefreshSavedSets()
    {
        SavedSets.Clear();
        var inv = CultureInfo.InvariantCulture;
        var classes = (TalentClasses.Count > 0 ? TalentClasses.ToList() : _classes.ToList())
            .GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().Name);
        string ClassName(int id) => classes.GetValueOrDefault(id) ?? "";
        foreach (var g in _gearSets.List().OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
        {
            var detail = g.ClassId > 0 ? $"{ClassName(g.ClassId)}, level {g.Level.ToString(inv)}" : "";
            SavedSets.Add(new SavedSetRow("Gear", g.Id, g.ClassId, g.Name, detail));
        }
        foreach (var (classId, className) in classes.OrderBy(c => c.Value))
        foreach (var t in _talentBuilds.List(classId))
            SavedSets.Add(new SavedSetRow("Talents", t.Id, classId, t.Name, $"{className}, level {t.Level.ToString(inv)}"));
    }

    [RelayCommand]
    private void DeleteSavedSet(SavedSetRow? row)
    {
        if (row is null) return;
        var deleted = new List<string>();
        var talentClasses = new HashSet<int>();
        if (row.IsGear)
        {
            _gearSets.Delete(row.Id);
            _upgradeList.RemoveSet(row.Id);
            deleted.Add($"gear set {row.Name}");
            if (DeleteMatchingTalents)
            {
                foreach (var t in SavedSets.Where(s => !s.IsGear && string.Equals(s.Name, row.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    DeleteTalentSetRow(t);
                    talentClasses.Add(t.ClassId);
                }
                if (talentClasses.Count > 0) deleted.Add("its talent set");
            }
            ReloadGearSets(SelectedGearSet?.Id == row.Id ? null : SelectedGearSet?.Id);
        }
        else
        {
            DeleteTalentSetRow(row);
            talentClasses.Add(row.ClassId);
            deleted.Add($"talent set {row.Name}");
        }

        // The Talents page and the calculator follow (a class left with no set gets an empty "Main").
        if (SelectedTalentClass is { } shown && talentClasses.Contains(shown.Id))
            LoadTalentSets(SelectedTalentSet?.Id); // a deleted one isn't there anymore: the class's active (or first) set
        if (_characterLoaded && CalcClass is { } calc && talentClasses.Contains(calc.Id)) RefreshCalcTalentSets();
        RefreshSavedSets();
        Toast("Deleted " + string.Join(" and ", deleted) + ".");
    }

    private void DeleteTalentSetRow(SavedSetRow row)
    {
        if (SelectedTalentSet?.Id == row.Id) FlushTalentSave();
        _talentBuilds.Delete(row.Id);
    }
}
