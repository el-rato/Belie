using WallpaperProfiles.Engine;
using Xunit;

namespace WallpaperProfiles.Tests;

public sealed class WeatherLocationTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
    private int _asked;

    public WeatherLocationTests() => WeatherLocation.Forget();
    public void Dispose() => WeatherLocation.Forget();

    private Task<Spot?> Fails() { _asked++; throw new TimeoutException(); }
    private Task<Spot?> Off() { _asked++; return Task.FromResult<Spot?>(null); }
    private Task<Spot?> Finds() { _asked++; return Task.FromResult<Spot?>(new Spot(1, 2, "Here")); }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AfterAFailureWindowsIsLeftAloneForAWhile(bool throws)
    {
        Func<Task<Spot?>> find = throws ? Fails : Off;
        for (var second = 0; second < 120; second += 5) Assert.Null(await WeatherLocation.LookUpAsync(find, Start.AddSeconds(second)));
        Assert.Equal(1, _asked);
        Assert.Equal("Here", (await WeatherLocation.LookUpAsync(Finds, Start.AddMinutes(2)))?.Name);
        Assert.Equal(2, _asked);
    }

    [Fact]
    public async Task SomeoneWaitingForTheAnswerIsNotHeldBack()
    {
        Assert.Null(await WeatherLocation.LookUpAsync(Fails, Start));
        WeatherLocation.RetryNow();
        Assert.NotNull(await WeatherLocation.LookUpAsync(Finds, Start.AddSeconds(1)));
    }

    [Fact]
    public async Task TheLastPositionIsKeptThroughAFailure()
    {
        await WeatherLocation.LookUpAsync(Finds, Start);
        await WeatherLocation.LookUpAsync(Finds, Start.AddMinutes(59));
        Assert.Equal(1, _asked);
        Assert.Equal("Here", (await WeatherLocation.LookUpAsync(Fails, Start.AddMinutes(61)))?.Name);
        Assert.Equal("Here", (await WeatherLocation.LookUpAsync(Fails, Start.AddMinutes(62)))?.Name);
        Assert.Equal(2, _asked);
    }
}
