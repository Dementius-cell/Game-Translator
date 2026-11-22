using System.IO;
using Microsoft.Data.Sqlite;
using GameTranslator.Application.Cache;
using GameTranslator.Infrastructure.Cache;

namespace GameTranslator.Tests.Infrastructure;

public sealed class SqliteTranslationCacheRepositoryTests : IDisposable
{
    [Fact]
    public async Task GetAsync_WhenStatisticsWriteFails_RollsBackHitBeforeRetry()
    {
        var repository = CreateRepository();
        var key = new TranslationCacheKey("Google", "en", "ru", "Menu label");
        await repository.SaveAsync(new TranslationCacheEntry(key, "Cached", Now, Now.AddDays(1), Now, 0));

        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(workingDirectory, "translations.db"),
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER reject_hit BEFORE INSERT ON cache_statistics
            WHEN NEW.name = 'persistent_hits' BEGIN SELECT RAISE(ABORT, 'injected failure'); END;
            """;
        await command.ExecuteNonQueryAsync();

        await Assert.ThrowsAsync<SqliteException>(() => repository.GetAsync(key, Now.AddSeconds(1)));
        command.CommandText = "DROP TRIGGER reject_hit";
        await command.ExecuteNonQueryAsync();
        var entry = await repository.GetAsync(key, Now.AddSeconds(2));
        Assert.NotNull(entry);
        Assert.Equal(1, entry.HitCount);
        Assert.Equal(Now.AddDays(1), entry.ExpiresAt);
        command.CommandText = "SELECT value FROM cache_statistics WHERE name = 'persistent_hits'";
        Assert.Equal(1L, await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task DeleteAllAsync_RemovesUnexpiredEntriesAcrossInstances()
    {
        var repository = CreateRepository();
        var key = new TranslationCacheKey("BingWeb", "auto", "ru", "Hello");
        await repository.SaveAsync(new TranslationCacheEntry(key, "Old", Now, Now.AddDays(30), Now, 0));
        Assert.Equal(1, await repository.DeleteAllAsync());
        Assert.Null(await CreateRepository().GetAsync(key, Now));
        Assert.Equal(0, await repository.DeleteAllAsync());
    }

    private static readonly DateTimeOffset Now = new(2026, 6, 19, 12, 0, 0, TimeSpan.Zero);
    private readonly string workingDirectory = Path.Combine(
        Path.GetTempPath(),
        "GameTranslator.Tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveAndGetAsync_PersistsEntryAcrossRepositoryInstances()
    {
        var key = new TranslationCacheKey("Google", "en", "ru", "Hello");
        var firstRepository = CreateRepository();
        await firstRepository.SaveAsync(
            new TranslationCacheEntry(
                key,
                "Привет",
                Now,
                Now.AddDays(30),
                Now,
                hitCount: 0));
        var secondRepository = CreateRepository();

        var entry = await secondRepository.GetAsync(key, Now.AddMinutes(1));

        Assert.NotNull(entry);
        Assert.Equal("Привет", entry.TranslatedText);
        Assert.Equal("Google", entry.Key.Provider);
        Assert.Equal("en", entry.Key.SourceLanguage);
        Assert.Equal("ru", entry.Key.TargetLanguage);
        Assert.Equal(1, entry.HitCount);
    }

    [Fact]
    public async Task GetAsync_WhenEntryIsExpired_ReturnsNull()
    {
        var key = new TranslationCacheKey("Google", "en", "ru", "Hello");
        var repository = CreateRepository();
        await repository.SaveAsync(
            new TranslationCacheEntry(
                key,
                "Old",
                Now.AddDays(-31),
                Now.AddDays(-1),
                Now.AddDays(-2),
                hitCount: 0));

        var entry = await repository.GetAsync(key, Now);

        Assert.Null(entry);
    }

    [Fact]
    public async Task DeleteExpiredAsync_RemovesOnlyExpiredEntries()
    {
        var repository = CreateRepository();
        var expiredKey = new TranslationCacheKey("Google", "en", "ru", "Expired");
        var freshKey = new TranslationCacheKey("Google", "en", "ru", "Fresh");
        await repository.SaveAsync(
            new TranslationCacheEntry(
                expiredKey,
                "Old",
                Now.AddDays(-31),
                Now.AddDays(-1),
                Now.AddDays(-2),
                hitCount: 0));
        await repository.SaveAsync(
            new TranslationCacheEntry(
                freshKey,
                "Fresh",
                Now,
                Now.AddDays(30),
                Now,
                hitCount: 0));

        var deleted = await repository.DeleteExpiredAsync(Now);

        Assert.Equal(1, deleted);
        Assert.Null(await repository.GetAsync(expiredKey, Now));
        Assert.NotNull(await repository.GetAsync(freshKey, Now));
    }

    public void Dispose()
    {
        if (Directory.Exists(workingDirectory))
        {
            Directory.Delete(workingDirectory, recursive: true);
        }
    }

    private SqliteTranslationCacheRepository CreateRepository()
    {
        return new SqliteTranslationCacheRepository(
            new TranslationCacheStorageOptions(Path.Combine(workingDirectory, "translations.db")));
    }
}
