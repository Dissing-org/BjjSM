using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using BjjSM.Client.Models;
using BjjSM.Client.Pages;
using BjjSM.Client.Services;
using BjjSM.Modules.Curriculum.Domain;
using BjjSM.SharedKernel;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BjjSM.Client.Tests;

public class AnnualWheelPageTests
{
    private sealed class FakeNavigationManager : NavigationManager
    {
        public string? LastNavigatedUri { get; private set; }

        public FakeNavigationManager()
        {
            Initialize("https://localhost/", "https://localhost/annual-wheel");
        }

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            LastNavigatedUri = uri;
            Uri = ToAbsoluteUri(uri).ToString();
        }
    }

    private sealed class FakeAnnualWheelApiClient : IAnnualWheelApiClient
    {
        private readonly IReadOnlyList<CurriculumThemeDto> _themes;
        private AnnualWheelDto _wheel;

        public Result<AnnualWheelDto>? GetWheelOverride { get; set; }
        public int InstantiateCallCount { get; private set; }
        public int? LastInstantiatedMonth { get; private set; }

        public FakeAnnualWheelApiClient(int year = 2026, params int[] instantiatedMonths)
        {
            _themes = CreatePresetThemeDtos();
            var instantiatedSet = instantiatedMonths.ToHashSet();
            var slots = new List<AnnualWheelSlotDto>(12);
            for (var month = 1; month <= 12; month++)
            {
                var theme = _themes[month - 1];
                var isInstantiated = instantiatedSet.Contains(month);
                slots.Add(new AnnualWheelSlotDto(
                    Guid.NewGuid(),
                    month,
                    theme.Id,
                    theme.Name,
                    theme.DefaultObjective,
                    isInstantiated,
                    isInstantiated ? Guid.NewGuid() : null));
            }

            _wheel = new AnnualWheelDto(
                Guid.NewGuid(),
                Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                Guid.Parse("11111111-1111-1111-1111-111111111111"),
                year,
                WheelStatus.Active,
                DateTime.UtcNow,
                DateTime.UtcNow,
                slots);
        }

        public Task<Result<AnnualWheelDto>> GetWheelAsync(Guid academyId, Guid programId, int year, CancellationToken ct = default)
        {
            if (GetWheelOverride is not null)
            {
                return Task.FromResult(GetWheelOverride);
            }

            if (_wheel.Year != year)
            {
                _wheel = _wheel with { Year = year };
            }

            return Task.FromResult(Result.Success(_wheel));
        }

        public Task<Result<AnnualWheelDto>> SwapMonthsAsync(Guid wheelId, int monthA, int monthB, CancellationToken ct = default)
        {
            var slotA = _wheel.Slots.First(s => s.Month == monthA);
            var slotB = _wheel.Slots.First(s => s.Month == monthB);

            var updated = _wheel.Slots
                .Select(s =>
                {
                    if (s.Month == monthA)
                    {
                        return s with { ThemeId = slotB.ThemeId, ThemeName = slotB.ThemeName, Objective = slotB.Objective };
                    }
                    if (s.Month == monthB)
                    {
                        return s with { ThemeId = slotA.ThemeId, ThemeName = slotA.ThemeName, Objective = slotA.Objective };
                    }
                    return s;
                })
                .ToList();

            _wheel = _wheel with { Slots = updated };
            return Task.FromResult(Result.Success(_wheel));
        }

        public Task<Result<AnnualWheelDto>> AssignThemeAsync(Guid wheelId, int month, Guid themeId, string? customObjective, CancellationToken ct = default)
        {
            var theme = _themes.First(t => t.Id == themeId);
            var updated = _wheel.Slots
                .Select(s => s.Month == month
                    ? s with
                    {
                        ThemeId = theme.Id,
                        ThemeName = theme.Name,
                        Objective = customObjective ?? theme.DefaultObjective
                    }
                    : s)
                .ToList();

            _wheel = _wheel with { Slots = updated };
            return Task.FromResult(Result.Success(_wheel));
        }

        public Task<Result<MonthlyPlanDto>> InstantiateMonthAsync(Guid wheelId, int month, Guid instructorId, CancellationToken ct = default)
        {
            InstantiateCallCount++;
            LastInstantiatedMonth = month;

            var planId = Guid.NewGuid();
            var updated = _wheel.Slots
                .Select(s => s.Month == month
                    ? s with { IsInstantiated = true, MonthlyPlanId = planId }
                    : s)
                .ToList();
            _wheel = _wheel with { Slots = updated };

            var slot = _wheel.Slots.First(s => s.Month == month);
            var plan = new MonthlyPlanDto(
                planId,
                _wheel.AcademyId,
                _wheel.ProgramId,
                _wheel.Year,
                month,
                slot.Objective,
                PlanStatus.Draft,
                DateTime.UtcNow,
                null,
                []);

            return Task.FromResult(Result.Success(plan));
        }

        public Task<IReadOnlyList<CurriculumThemeDto>> GetThemesAsync(CancellationToken ct = default) =>
            Task.FromResult(_themes);

        private static IReadOnlyList<CurriculumThemeDto> CreatePresetThemeDtos() =>
            CurriculumThemePresets.All
                .Select(t => new CurriculumThemeDto(
                    t.Id,
                    t.Name,
                    t.Category,
                    t.DefaultObjective,
                    t.DefaultDrills
                        .Select(d => new ThemeDrillTemplateDto(
                            d.Id,
                            d.Title,
                            d.Category,
                            d.CoachingNotes,
                            d.ReferenceUrl,
                            d.TargetWeekNumber,
                            d.SortOrder))
                        .ToList()))
                .ToList();
    }

    private sealed class TestableAnnualWheelPage : AnnualWheelPage
    {
        public Task InitializeAsync() => OnInitializedAsync();

        public int SelectedYear
        {
            get => _selectedYear;
            set => _selectedYear = value;
        }

        public int SelectedMonth
        {
            get => _selectedMonth;
            set => _selectedMonth = value;
        }

        public int InspectedMonth => _inspectedMonth;
        public AnnualWheelSlotDto? InspectedSlot => _inspectedSlot;
        public AnnualWheelDto? Wheel => _wheel;

        public string ActiveCategoryFilter
        {
            get => _activeCategoryFilter;
            set => _activeCategoryFilter = value;
        }

        public string SelectedLibraryCategory
        {
            get => _selectedLibraryCategory;
            set => _selectedLibraryCategory = value;
        }

        public string ThemeSearchQuery
        {
            get => _themeSearchQuery;
            set => _themeSearchQuery = value;
        }

        public IReadOnlyList<CurriculumThemeDto> AvailableThemes => _availableThemes;
        public IReadOnlyList<CurriculumThemeDto> GetFilteredThemes() => FilteredThemes.ToList();

        public void HoverSector(int month) => OnMouseEnterSector(month);
        public void LeaveSector(int month) => OnMouseLeaveSector(month);
        public void ClickTheme(Guid themeId) => OnClickTheme(themeId);
        public Task ClickMonthAsync(int month) => OnClickMonthSlotAsync(month);
        public void DragStartTheme(Guid themeId) => OnDragStartTheme(themeId);
        public void DragStartMonth(int month) => OnDragStartMonth(month);
        public Task DropOnMonthAsync(int month) => OnDropOnMonthAsync(month);
        public void ToggleSwap() => ToggleSwapMode();
        public Task InstantiateAsync() => InstantiateCurrentMonthAsync();
        public void GoToPlanner() => NavigateToPlanner();
        public bool CheckMonthDimmed(Guid themeId) => IsMonthDimmed(themeId);
        public string SectorCss(AnnualWheelSlotDto slot) =>
            GetSectorCssClass(slot, GetMonthTimelineStatus(_wheel!.Year, slot.Month));
        public string CardCss(AnnualWheelSlotDto slot) =>
            GetMonthCardCssClass(slot, GetMonthTimelineStatus(_wheel!.Year, slot.Month));
    }

    private static async Task<string> RenderPageHtmlAsync(
        IAnnualWheelApiClient apiClient,
        NavigationManager? navigation = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(apiClient);
        services.AddSingleton(navigation ?? new FakeNavigationManager());

        await using var serviceProvider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(serviceProvider, NullLoggerFactory.Instance);

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<AnnualWheelPage>();
            return output.ToHtmlString();
        });
    }

    private static TestableAnnualWheelPage CreateTestablePage(
        FakeAnnualWheelApiClient apiClient,
        FakeNavigationManager? navigation = null)
    {
        var page = new TestableAnnualWheelPage();
        var wheelApiProp = typeof(AnnualWheelPage).GetProperty(
            "WheelApi",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        var navProp = typeof(AnnualWheelPage).GetProperty(
            "Navigation",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

        Assert.NotNull(wheelApiProp);
        Assert.NotNull(navProp);

        wheelApiProp.SetValue(page, apiClient);
        navProp.SetValue(page, navigation ?? new FakeNavigationManager());
        return page;
    }

    [Fact]
    public void BuildWheelSectors_ShouldProduce12ValidClockwiseSectorsWithInvariantPaths()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var daDk = new CultureInfo("da-DK");
            CultureInfo.CurrentCulture = daDk;
            CultureInfo.CurrentUICulture = daDk;

            var sectors = AnnualWheelPage.BuildWheelSectors();

            Assert.Equal(12, sectors.Count);
            Assert.Equal("JAN", sectors[0].ShortName);
            Assert.Equal("DEC", sectors[11].ShortName);

            string[] expectedShortNames =
            [
                "JAN", "FEB", "MAR", "APR", "MAJ", "JUN",
                "JUL", "AUG", "SEP", "OKT", "NOV", "DEC"
            ];

            for (var i = 0; i < 12; i++)
            {
                var sector = sectors[i];
                Assert.Equal(i + 1, sector.Month);
                Assert.Equal(expectedShortNames[i], sector.ShortName);
                Assert.StartsWith("M ", sector.PathData);
                Assert.EndsWith(" Z", sector.PathData);
                Assert.Contains(" A 236.00 236.00 0 0 1 ", sector.PathData);
                Assert.Contains(" A 128.00 128.00 0 0 0 ", sector.PathData);
                Assert.DoesNotContain(",", sector.PathData);

                var distance = Math.Sqrt(Math.Pow(sector.LabelX - 270.0, 2) + Math.Pow(sector.LabelY - 270.0, 2));
                Assert.Equal(182.0, distance, precision: 2);
            }

            Assert.True(sectors[0].LabelX > 270 && sectors[0].LabelY < 270);
            Assert.True(sectors[3].LabelX > 270 && sectors[3].LabelY > 270);
            Assert.True(sectors[6].LabelX < 270 && sectors[6].LabelY > 270);
            Assert.True(sectors[9].LabelX < 270 && sectors[9].LabelY < 270);
            Assert.True(sectors[11].LabelX < 270 && sectors[11].LabelY < 270);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Theory]
    [InlineData(2026, 1, 1, 5)]
    [InlineData(2026, 6, 23, 27)]
    [InlineData(2026, 8, 31, 36)]
    [InlineData(2027, 1, 53, 4)]
    public void GetIsoWeekRange_ShouldReturnFirstAndLastIsoWeekOfMonth(
        int year,
        int month,
        int expectedStartWeek,
        int expectedEndWeek)
    {
        var (startWeek, endWeek) = AnnualWheelPage.GetIsoWeekRange(year, month);

        Assert.Equal(expectedStartWeek, startWeek);
        Assert.Equal(expectedEndWeek, endWeek);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void GetIsoWeekRange_InvalidMonth_ThrowsArgumentOutOfRangeException(int invalidMonth)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AnnualWheelPage.GetIsoWeekRange(2026, invalidMonth));
    }

    [Fact]
    public void GetMonthTimelineStatus_ShouldClassifyPastCurrentUpcomingAndPlannedMonths()
    {
        var juneToday = new DateOnly(2026, 6, 15);

        Assert.Equal(MonthTimelineStatus.Completed, AnnualWheelPage.GetMonthTimelineStatus(2025, 12, juneToday));
        Assert.Equal(MonthTimelineStatus.Completed, AnnualWheelPage.GetMonthTimelineStatus(2026, 5, juneToday));
        Assert.Equal(MonthTimelineStatus.Active, AnnualWheelPage.GetMonthTimelineStatus(2026, 6, juneToday));
        Assert.Equal(MonthTimelineStatus.Upcoming, AnnualWheelPage.GetMonthTimelineStatus(2026, 7, juneToday));
        Assert.Equal(MonthTimelineStatus.Planned, AnnualWheelPage.GetMonthTimelineStatus(2026, 8, juneToday));
        Assert.Equal(MonthTimelineStatus.Planned, AnnualWheelPage.GetMonthTimelineStatus(2027, 1, juneToday));

        var decemberToday = new DateOnly(2026, 12, 2);
        Assert.Equal(MonthTimelineStatus.Completed, AnnualWheelPage.GetMonthTimelineStatus(2026, 11, decemberToday));
        Assert.Equal(MonthTimelineStatus.Active, AnnualWheelPage.GetMonthTimelineStatus(2026, 12, decemberToday));
        Assert.Equal(MonthTimelineStatus.Upcoming, AnnualWheelPage.GetMonthTimelineStatus(2027, 1, decemberToday));
        Assert.Equal(MonthTimelineStatus.Planned, AnnualWheelPage.GetMonthTimelineStatus(2027, 2, decemberToday));

        Assert.Equal("Afsluttet", AnnualWheelPage.GetTimelineStatusLabel(MonthTimelineStatus.Completed));
        Assert.Equal("Aktiv måned", AnnualWheelPage.GetTimelineStatusLabel(MonthTimelineStatus.Active));
        Assert.Equal("Kommende", AnnualWheelPage.GetTimelineStatusLabel(MonthTimelineStatus.Upcoming));
        Assert.Equal("Planlagt", AnnualWheelPage.GetTimelineStatusLabel(MonthTimelineStatus.Planned));
    }

    [Fact]
    public async Task AnnualWheelPage_RendersWheelSectorsGridInspectorAndThemeLibrary()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var daDk = new CultureInfo("da-DK");
            CultureInfo.CurrentCulture = daDk;
            CultureInfo.CurrentUICulture = daDk;

            var apiClient = new FakeAnnualWheelApiClient(2026, instantiatedMonths: [1, 4]);
            var html = await RenderPageHtmlAsync(apiClient);
            var decoded = WebUtility.HtmlDecode(html);

            Assert.Contains("Årshjul & Pensumarkitektur", decoded);
            Assert.Contains("12 måneders samlet pensum", decoded);
            Assert.Contains("52 ugers taktisk cyklus", decoded);
            Assert.Contains("2 / 12 oprettet", decoded);
            Assert.Contains(">2025<", html);
            Assert.Contains(">2026<", html);
            Assert.Contains(">2027<", html);
            Assert.Contains("Opdater", decoded);

            foreach (var pill in new[] { "Alle", "Guard", "Passing", "Submissions", "Escapes", "Takedowns", "Back Control", "Leglocks" })
            {
                Assert.Contains($">{pill}<", decoded);
            }

            Assert.Contains("viewBox=\"0 0 540 540\"", html);
            Assert.Contains("ÅRSHJUL", decoded);
            Assert.Contains("12 måneders cyklus", decoded);

            var sectorMatches = Regex.Matches(html, @"<g\b[^>]*\bclass=""wheel-sector(?:\s|"")");
            Assert.Equal(12, sectorMatches.Count);

            foreach (var shortName in new[] { "JAN", "FEB", "MAR", "APR", "MAJ", "JUN", "JUL", "AUG", "SEP", "OKT", "NOV", "DEC" })
            {
                Assert.Contains($">{shortName}<", html);
            }

            var labelAttrMatches = Regex.Matches(html, @"class=""wheel-sector-label""\s+x=""([^""]+)""\s+y=""([^""]+)""");
            Assert.Equal(12, labelAttrMatches.Count);
            foreach (Match match in labelAttrMatches)
            {
                Assert.DoesNotContain(",", match.Groups[1].Value);
                Assert.DoesNotContain(",", match.Groups[2].Value);
            }

            Assert.Contains("Aktiv Sektor", decoded);
            Assert.Contains("4 teknikker/drills", decoded);
            Assert.Contains("Byt måned", decoded);
            Assert.Contains("Q1", decoded);
            Assert.Contains("Q2", decoded);
            Assert.Contains("Q3-Q4", decoded);

            Assert.Contains("Læreplan Måned for Måned", decoded);
            Assert.Contains("row row-cols-1 row-cols-md-2 row-cols-xl-3 g-3", html);
            var monthCardMatches = Regex.Matches(html, @"<button\b[^>]*\bmonth-slot-card\b");
            Assert.Equal(12, monthCardMatches.Count);
            Assert.Contains("✓ I pensum", decoded);

            Assert.Contains("Temabibliotek", decoded);
            Assert.Contains("id=\"theme-search-input\"", html);
            var themeCardMatches = Regex.Matches(html, @"<button\b[^>]*\btheme-card\b");
            Assert.Equal(12, themeCardMatches.Count);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Fact]
    public async Task AnnualWheelPage_WhenWheelLoadFails_RendersAlertMessage()
    {
        var apiClient = new FakeAnnualWheelApiClient
        {
            GetWheelOverride = Result.Failure<AnnualWheelDto>("Kunne ikke hente årshjul fra server.")
        };

        var html = await RenderPageHtmlAsync(apiClient);
        var decoded = WebUtility.HtmlDecode(html);

        Assert.Contains("role=\"alert\"", html);
        Assert.Contains("Kunne ikke hente årshjul fra server.", decoded);
        Assert.DoesNotContain("viewBox=\"0 0 540 540\"", html);
    }

    [Fact]
    public async Task AnnualWheelPage_HoverCategoryFilterAndActions_UpdateStateAsExpected()
    {
        var apiClient = new FakeAnnualWheelApiClient(2026, instantiatedMonths: [1]);
        var nav = new FakeNavigationManager();
        var page = CreateTestablePage(apiClient, nav);
        await page.InitializeAsync();

        page.SelectedMonth = 1;
        Assert.Equal(1, page.InspectedMonth);
        page.HoverSector(4);
        Assert.Equal(4, page.InspectedMonth);
        Assert.Equal(4, page.InspectedSlot?.Month);
        page.LeaveSector(4);
        Assert.Equal(1, page.InspectedMonth);

        page.ActiveCategoryFilter = "Guard";
        var janSlot = page.Wheel!.Slots.First(s => s.Month == 1);
        var febSlot = page.Wheel!.Slots.First(s => s.Month == 2);
        Assert.False(page.CheckMonthDimmed(janSlot.ThemeId));
        Assert.True(page.CheckMonthDimmed(febSlot.ThemeId));
        Assert.Contains("is-filter-match", page.SectorCss(janSlot));
        Assert.Contains("is-dimmed", page.SectorCss(febSlot));
        Assert.Contains("is-dimmed", page.CardCss(febSlot));

        page.SelectedLibraryCategory = "Guard";
        page.ThemeSearchQuery = "Butterfly";
        var filtered = page.GetFilteredThemes();
        Assert.Single(filtered);
        Assert.Contains("Butterfly", filtered[0].Name);

        var guardTheme = page.AvailableThemes.First(t => t.Name.Contains("Closed Guard"));
        page.DragStartTheme(guardTheme.Id);
        await page.DropOnMonthAsync(2);
        Assert.Equal(guardTheme.Id, page.Wheel.Slots.First(s => s.Month == 2).ThemeId);
        Assert.Equal(2, page.SelectedMonth);

        var takedownTheme = page.AvailableThemes.First(t => t.Category == "Takedowns");
        page.ClickTheme(takedownTheme.Id);
        await page.ClickMonthAsync(5);
        Assert.Equal(takedownTheme.Id, page.Wheel.Slots.First(s => s.Month == 5).ThemeId);

        page.DragStartMonth(5);
        await page.DropOnMonthAsync(6);
        Assert.Equal(takedownTheme.Id, page.Wheel.Slots.First(s => s.Month == 6).ThemeId);

        page.SelectedMonth = 2;
        page.ToggleSwap();
        await page.ClickMonthAsync(3);
        Assert.Equal(3, page.SelectedMonth);
        Assert.Equal(guardTheme.Id, page.Wheel.Slots.First(s => s.Month == 3).ThemeId);

        await page.InstantiateAsync();
        Assert.Equal(1, apiClient.InstantiateCallCount);
        Assert.Equal(3, apiClient.LastInstantiatedMonth);
        Assert.True(page.Wheel.Slots.First(s => s.Month == 3).IsInstantiated);

        page.GoToPlanner();
        Assert.Equal($"/curriculum?year={page.SelectedYear}&month=3", nav.LastNavigatedUri);
    }
}
