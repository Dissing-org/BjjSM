using System.Globalization;
using BjjSM.Client.Models;
using BjjSM.Client.Services;
using BjjSM.Modules.Curriculum.Domain;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace BjjSM.Client.Pages;

public record WheelSectorGeometry(
    int Month,
    string PathData,
    double LabelX,
    double LabelY,
    string ShortName);

public enum MonthTimelineStatus
{
    Completed,
    Active,
    Upcoming,
    Planned
}

public partial class AnnualWheelPage : ComponentBase
{
    [Inject]
    protected IAnnualWheelApiClient WheelApi { get; set; } = default!;

    [Inject]
    protected NavigationManager Navigation { get; set; } = default!;

    private readonly Guid _academyId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private readonly Guid _programId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static readonly CultureInfo DaDkCulture = CultureInfo.GetCultureInfo("da-DK");
    private static readonly string[] MonthShortNames =
    [
        "JAN", "FEB", "MAR", "APR", "MAJ", "JUN",
        "JUL", "AUG", "SEP", "OKT", "NOV", "DEC"
    ];

    private static readonly string[] CoreFilterCategories =
    [
        "Alle", "Guard", "Passing", "Submissions", "Escapes", "Takedowns"
    ];

    private static readonly IReadOnlyList<WheelSectorGeometry> WheelSectors = CreateWheelSectors();

    protected int _selectedYear = DateTime.Today.Year is >= 2025 and <= 2027 ? DateTime.Today.Year : 2026;
    protected int _selectedMonth = DateTime.Today.Month;
    protected int? _hoveredMonth;
    protected AnnualWheelDto? _wheel;

    protected int _inspectedMonth => _hoveredMonth ?? _selectedMonth;
    protected AnnualWheelSlotDto? _inspectedSlot => _wheel?.Slots.FirstOrDefault(s => s.Month == _inspectedMonth);
    protected CurriculumThemeDto? _inspectedTheme => _availableThemes.FirstOrDefault(t => t.Id == _inspectedSlot?.ThemeId);

    protected bool _isLoading = true;
    protected string? _errorMessage;
    protected string? _successMessage;

    protected Guid? _draggedThemeId;
    protected int? _draggedMonth;
    protected int? _hoveredDropMonth;

    protected Guid? _selectedThemeToPlace;
    protected int? _selectedMonthToSwap;

    protected IReadOnlyList<CurriculumThemeDto> _availableThemes = [];
    protected string _activeCategoryFilter = "Alle";
    protected string _selectedLibraryCategory = "Alle";
    protected string _themeSearchQuery = string.Empty;
    protected bool _isInstantiating;

    public static IReadOnlyList<WheelSectorGeometry> BuildWheelSectors() => WheelSectors;

    public static MonthTimelineStatus GetMonthTimelineStatus(int wheelYear, int month) =>
        GetMonthTimelineStatus(wheelYear, month, DateOnly.FromDateTime(DateTime.Today));

    public static MonthTimelineStatus GetMonthTimelineStatus(int wheelYear, int month, DateOnly today)
    {
        if (month is < 1 or > 12)
            throw new ArgumentOutOfRangeException(nameof(month), month, "Month must be between 1 and 12.");

        if (wheelYear < today.Year || (wheelYear == today.Year && month < today.Month))
            return MonthTimelineStatus.Completed;

        if (wheelYear == today.Year && month == today.Month)
            return MonthTimelineStatus.Active;

        if ((wheelYear == today.Year && month == today.Month + 1) ||
            (wheelYear == today.Year + 1 && today.Month == 12 && month == 1))
            return MonthTimelineStatus.Upcoming;

        return MonthTimelineStatus.Planned;
    }

    public static string GetTimelineStatusLabel(MonthTimelineStatus status) => status switch
    {
        MonthTimelineStatus.Completed => "Afsluttet",
        MonthTimelineStatus.Active => "Aktiv måned",
        MonthTimelineStatus.Upcoming => "Kommende",
        _ => "Planlagt"
    };

    public static (int StartWeek, int EndWeek) GetIsoWeekRange(int year, int month)
    {
        if (month is < 1 or > 12)
            throw new ArgumentOutOfRangeException(nameof(month), month, "Month must be between 1 and 12.");

        var firstDay = new DateTime(year, month, 1);
        var lastDay = new DateTime(year, month, DateTime.DaysInMonth(year, month));
        return (ISOWeek.GetWeekOfYear(firstDay), ISOWeek.GetWeekOfYear(lastDay));
    }

    public static string GetMonthShortName(int month) =>
        month is >= 1 and <= 12
            ? MonthShortNames[month - 1]
            : throw new ArgumentOutOfRangeException(nameof(month), month, "Month must be between 1 and 12.");

    public static string GetMonthName(int month)
    {
        if (month is < 1 or > 12)
            throw new ArgumentOutOfRangeException(nameof(month), month, "Month must be between 1 and 12.");

        var name = DaDkCulture.DateTimeFormat.GetMonthName(month);
        return string.IsNullOrEmpty(name) ? name : char.ToUpper(name[0], DaDkCulture) + name[1..];
    }

    private IEnumerable<string> WheelFilterCategories =>
        CoreFilterCategories.Concat(
            _availableThemes
                .Select(t => t.Category)
                .Where(c => !string.IsNullOrWhiteSpace(c) &&
                            !CoreFilterCategories.Contains(c, StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase));

    private IEnumerable<string> LibraryCategories =>
        new[] { "Alle" }.Concat(
            _availableThemes
                .Select(t => t.Category)
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase));

    protected IEnumerable<CurriculumThemeDto> FilteredThemes =>
        _availableThemes.Where(t =>
            (_selectedLibraryCategory == "Alle" ||
             string.Equals(t.Category, _selectedLibraryCategory, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(_themeSearchQuery) ||
             t.Name.Contains(_themeSearchQuery, StringComparison.OrdinalIgnoreCase) ||
             t.Category.Contains(_themeSearchQuery, StringComparison.OrdinalIgnoreCase) ||
             t.DefaultObjective.Contains(_themeSearchQuery, StringComparison.OrdinalIgnoreCase) ||
             t.DefaultDrills.Any(d => d.Title.Contains(_themeSearchQuery, StringComparison.OrdinalIgnoreCase))));

    private bool IsCategoryFilterActive =>
        !string.Equals(_activeCategoryFilter, "Alle", StringComparison.OrdinalIgnoreCase);

    protected override async Task OnInitializedAsync()
    {
        await LoadWheelAsync();
        _availableThemes = await WheelApi.GetThemesAsync();
    }

    private async Task LoadWheelAsync()
    {
        _isLoading = true;
        _errorMessage = null;
        _hoveredMonth = null;
        _selectedThemeToPlace = null;
        _selectedMonthToSwap = null;

        try
        {
            var res = await WheelApi.GetWheelAsync(_academyId, _programId, _selectedYear);
            if (res.IsSuccess)
            {
                _wheel = res.Value;
                if (_wheel.Slots.All(s => s.Month != _selectedMonth) && _wheel.Slots.Count > 0)
                {
                    _selectedMonth = _wheel.Slots.Min(s => s.Month);
                }
            }
            else
            {
                _errorMessage = res.Error;
            }
        }
        finally
        {
            _isLoading = false;
        }
    }

    protected void OnMouseEnterSector(int month) => _hoveredMonth = month;

    protected void OnMouseLeaveSector(int month)
    {
        if (_hoveredMonth == month)
        {
            _hoveredMonth = null;
        }
    }

    protected void OnDragStartTheme(Guid themeId)
    {
        _draggedThemeId = themeId;
        _draggedMonth = null;
        _selectedThemeToPlace = null;
        _selectedMonthToSwap = null;
        _errorMessage = null;
        _successMessage = null;
    }

    protected void OnDragStartMonth(int month)
    {
        _draggedMonth = month;
        _draggedThemeId = null;
        _selectedThemeToPlace = null;
        _selectedMonthToSwap = null;
        _errorMessage = null;
        _successMessage = null;
    }

    protected void OnDragOverMonth(int month)
    {
        if (_hoveredDropMonth != month)
        {
            _hoveredDropMonth = month;
        }
    }

    protected void OnDragLeaveMonth(int month)
    {
        if (_hoveredDropMonth == month)
        {
            _hoveredDropMonth = null;
        }
    }

    protected void OnDragEnd()
    {
        _draggedThemeId = null;
        _draggedMonth = null;
        _hoveredDropMonth = null;
    }

    protected async Task OnDropOnMonthAsync(int targetMonth)
    {
        _hoveredDropMonth = null;
        _errorMessage = null;
        _successMessage = null;

        if (_wheel is null) return;

        var themeToAssign = _draggedThemeId;
        var monthToSwap = _draggedMonth;

        _draggedThemeId = null;
        _draggedMonth = null;

        if (themeToAssign.HasValue)
        {
            await AssignThemeToMonthAsync(targetMonth, themeToAssign.Value);
        }
        else if (monthToSwap.HasValue && monthToSwap.Value != targetMonth)
        {
            await SwapMonthsWithUpdateAsync(monthToSwap.Value, targetMonth);
        }
    }

    protected void OnClickTheme(Guid themeId)
    {
        _errorMessage = null;
        _selectedMonthToSwap = null;
        if (_selectedThemeToPlace == themeId)
        {
            _selectedThemeToPlace = null;
            _successMessage = null;
        }
        else
        {
            _selectedThemeToPlace = themeId;
            var theme = _availableThemes.FirstOrDefault(t => t.Id == themeId);
            _successMessage = $"Tema '{theme?.Name}' valgt. Klik på den måned, du vil placere det i.";
        }
    }

    protected async Task OnClickMonthSlotAsync(int month)
    {
        _errorMessage = null;

        if (_selectedThemeToPlace.HasValue)
        {
            var themeId = _selectedThemeToPlace.Value;
            _selectedThemeToPlace = null;
            await AssignThemeToMonthAsync(month, themeId);
            return;
        }

        if (_selectedMonthToSwap.HasValue)
        {
            var sourceMonth = _selectedMonthToSwap.Value;
            _selectedMonthToSwap = null;
            if (sourceMonth != month)
            {
                await SwapMonthsWithUpdateAsync(sourceMonth, month);
            }
            return;
        }

        _selectedMonth = month;
    }

    private async Task OnSectorKeyDownAsync(KeyboardEventArgs e, int month)
    {
        if (e.Key == "Enter")
        {
            await OnClickMonthSlotAsync(month);
        }
    }

    private async Task OnSectorKeyUpAsync(KeyboardEventArgs e, int month)
    {
        if (e.Key == " ")
        {
            await OnClickMonthSlotAsync(month);
        }
    }

    private async Task AssignThemeToMonthAsync(int targetMonth, Guid themeId)
    {
        if (_wheel is null) return;

        var theme = _availableThemes.FirstOrDefault(t => t.Id == themeId);
        var result = await WheelApi.AssignThemeAsync(_wheel.Id, targetMonth, themeId, null);
        if (result.IsSuccess)
        {
            _wheel = result.Value;
            _selectedMonth = targetMonth;
            _successMessage = $"Temaet '{(theme?.Name ?? "Valgt tema")}' blev tildelt til {GetMonthName(targetMonth)}!";
        }
        else
        {
            _errorMessage = result.Error;
        }
    }

    private async Task SwapMonthsWithUpdateAsync(int sourceMonth, int targetMonth)
    {
        if (_wheel is null) return;

        var result = await WheelApi.SwapMonthsAsync(_wheel.Id, sourceMonth, targetMonth);
        if (result.IsSuccess)
        {
            _wheel = result.Value;
            _selectedMonth = targetMonth;
            _successMessage = $"{GetMonthName(sourceMonth)} og {GetMonthName(targetMonth)} blev byttet om!";
        }
        else
        {
            _errorMessage = result.Error;
        }
    }

    protected void ToggleSwapMode()
    {
        _errorMessage = null;
        _selectedThemeToPlace = null;
        _selectedMonthToSwap = _selectedMonthToSwap.HasValue ? null : _selectedMonth;
    }

    private void ResetLibraryFilters()
    {
        _selectedLibraryCategory = "Alle";
        _themeSearchQuery = string.Empty;
    }

    protected async Task InstantiateCurrentMonthAsync()
    {
        if (_wheel is null || _inspectedSlot is null) return;

        _isInstantiating = true;
        _errorMessage = null;
        _successMessage = null;
        try
        {
            var result = await WheelApi.InstantiateMonthAsync(_wheel.Id, _selectedMonth, Guid.NewGuid());
            if (result.IsSuccess)
            {
                await LoadWheelAsync();
                _successMessage = $"{GetMonthName(_selectedMonth)} er nu oprettet i pensumplanlæggeren!";
            }
            else
            {
                _errorMessage = result.Error;
            }
        }
        finally
        {
            _isInstantiating = false;
        }
    }

    protected void NavigateToPlanner()
    {
        Navigation.NavigateTo($"/curriculum?year={_selectedYear}&month={_selectedMonth}");
    }

    private List<int> GetAssignedMonthsForTheme(Guid themeId)
    {
        if (_wheel is null) return [];
        return _wheel.Slots.Where(s => s.ThemeId == themeId).Select(s => s.Month).OrderBy(m => m).ToList();
    }

    private string GetThemeCategory(Guid themeId) =>
        _availableThemes.FirstOrDefault(t => t.Id == themeId)?.Category ?? "BJJ";

    private int GetThemeDrillCount(Guid themeId) =>
        _availableThemes.FirstOrDefault(t => t.Id == themeId)?.DefaultDrills.Count ?? 0;

    protected bool IsMonthFilterMatch(Guid themeId) =>
        IsCategoryFilterActive &&
        string.Equals(GetThemeCategory(themeId), _activeCategoryFilter, StringComparison.OrdinalIgnoreCase);

    protected bool IsMonthDimmed(Guid themeId) =>
        IsCategoryFilterActive && !IsMonthFilterMatch(themeId);

    private int GetQuarterInstantiatedCount(int startMonth, int endMonth) =>
        _wheel?.Slots.Count(s => s.Month >= startMonth && s.Month <= endMonth && s.IsInstantiated) ?? 0;

    protected string GetSectorCssClass(AnnualWheelSlotDto? slot, MonthTimelineStatus status)
    {
        if (slot is null) return "wheel-sector";

        var classes = new List<string> { "wheel-sector" };
        if (_selectedMonth == slot.Month) classes.Add("is-selected");
        if (_hoveredMonth == slot.Month) classes.Add("is-hovered");
        if (_hoveredDropMonth == slot.Month) classes.Add("is-drop-target");
        if (_selectedMonthToSwap == slot.Month) classes.Add("is-swap-source");
        if (status == MonthTimelineStatus.Active) classes.Add("is-active-month");
        if (slot.IsInstantiated) classes.Add("is-instantiated");
        if (IsMonthFilterMatch(slot.ThemeId)) classes.Add("is-filter-match");
        if (IsMonthDimmed(slot.ThemeId)) classes.Add("is-dimmed");
        return string.Join(" ", classes);
    }

    protected string GetMonthCardCssClass(AnnualWheelSlotDto slot, MonthTimelineStatus status)
    {
        var classes = new List<string> { "card", "h-100", "w-100", "text-start", "p-3", "month-slot-card", "position-relative" };
        if (_selectedMonth == slot.Month) classes.Add("is-selected");
        if (_hoveredDropMonth == slot.Month) classes.Add("is-drop-target");
        if (_selectedMonthToSwap == slot.Month) classes.Add("is-swap-source");
        if (status == MonthTimelineStatus.Active) classes.Add("is-active-month");
        if (IsMonthFilterMatch(slot.ThemeId)) classes.Add("is-filter-match");
        if (IsMonthDimmed(slot.ThemeId)) classes.Add("is-dimmed");
        return string.Join(" ", classes);
    }

    private static string GetTimelineStatusBadgeClass(MonthTimelineStatus status) => status switch
    {
        MonthTimelineStatus.Completed => "status-badge status-completed",
        MonthTimelineStatus.Active => "status-badge status-active",
        MonthTimelineStatus.Upcoming => "status-badge status-upcoming",
        _ => "status-badge status-planned"
    };

    private static string FormatTechniqueCategory(TechniqueCategory category) => category switch
    {
        TechniqueCategory.Warmup => "Opvarmning",
        TechniqueCategory.Technique => "Teknik",
        TechniqueCategory.SituationalDrill => "Situationsøvelse",
        TechniqueCategory.CoolDown => "Nedkøling",
        _ => category.ToString()
    };

    private static string FormatSvgNumber(double value) =>
        value.ToString("F2", CultureInfo.InvariantCulture);

    private static (double X, double Y) GetSectorIndicatorCoords(int month) =>
        PolarToCartesian(270.0, 214.0, -90.0 + (month - 0.5) * 30.0);

    private static (double X, double Y) PolarToCartesian(double center, double radius, double degrees)
    {
        var radians = degrees * (Math.PI / 180.0);
        return (center + radius * Math.Cos(radians), center + radius * Math.Sin(radians));
    }

    private static IReadOnlyList<WheelSectorGeometry> CreateWheelSectors()
    {
        const double center = 270.0;
        const double outerRadius = 236.0;
        const double innerRadius = 128.0;
        const double halfGapDegrees = 0.75;
        var labelRadius = (outerRadius + innerRadius) / 2.0;

        var sectors = new List<WheelSectorGeometry>(12);
        for (var month = 1; month <= 12; month++)
        {
            var startDeg = -90.0 + (month - 1) * 30.0 + halfGapDegrees;
            var endDeg = -90.0 + month * 30.0 - halfGapDegrees;
            var midDeg = -90.0 + (month - 0.5) * 30.0;

            var (ox1, oy1) = PolarToCartesian(center, outerRadius, startDeg);
            var (ox2, oy2) = PolarToCartesian(center, outerRadius, endDeg);
            var (ix2, iy2) = PolarToCartesian(center, innerRadius, endDeg);
            var (ix1, iy1) = PolarToCartesian(center, innerRadius, startDeg);
            var (labelX, labelY) = PolarToCartesian(center, labelRadius, midDeg);

            var pathData = string.Create(
                CultureInfo.InvariantCulture,
                $"M {ox1:F2} {oy1:F2} A {outerRadius:F2} {outerRadius:F2} 0 0 1 {ox2:F2} {oy2:F2} L {ix2:F2} {iy2:F2} A {innerRadius:F2} {innerRadius:F2} 0 0 0 {ix1:F2} {iy1:F2} Z");

            sectors.Add(new WheelSectorGeometry(month, pathData, labelX, labelY, GetMonthShortName(month)));
        }

        return sectors;
    }
}
