using Smartstore.Caching;
using Smartstore.Threading;

namespace Smartstore.Core.AI;

public class DefaultAIChatCache(ICacheManager cache) : IAIChatCache
{
    const string CacheKeyPrefix = "aichat:";

    private static readonly TimeSpan ChatCacheDuration = TimeSpan.FromMinutes(20);
    private readonly ICacheManager _cache = cache;

    public string GenerateSessionToken()
        => Guid.NewGuid().ToString("N");

    public Task<AIChat> GetAsync(string token)
    {
        Guard.NotEmpty(token);
        return _cache.GetAsync<AIChat>(BuildCacheKey(token));
    }

    public Task PutAsync(string token, AIChat chat, TimeSpan? slidingExpiration = null)
    {
        Guard.NotEmpty(token);
        Guard.NotNull(chat);

        return _cache.PutAsync(
            BuildCacheKey(token),
            chat,
            new CacheEntryOptions().SetSlidingExpiration(slidingExpiration ?? ChatCacheDuration));
    }

    public async Task UpdateIfExistsAsync(string token, AIChat chat)
    {
        Guard.NotEmpty(token);
        Guard.NotNull(chat);

        await using var handle = await AcquireLifecycleLockAsync(token);
        if (await GetAsync(token) != null)
        {
            await PutAsync(token, chat);
        }
    }

    public async Task RemoveAsync(string token)
    {
        if (token.HasValue())
        {
            await using var handle = await AcquireLifecycleLockAsync(token);
            await _cache.RemoveAsync(BuildCacheKey(token));
        }
    }

    private Task<ILockHandle> AcquireLifecycleLockAsync(string token)
        => _cache.GetLock("AI.ChatLifecycle." + token).AcquireAsync(TimeSpan.FromSeconds(5));

    private static string BuildCacheKey(string token)
        => CacheKeyPrefix + token;
}