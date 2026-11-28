using System.Security.Cryptography;
using System.Text;
using MongoDB.Bson;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tharga.Team;
using Tharga.Toolkit;
using Tharga.Toolkit.Password;

namespace Tharga.Team.Service;

/// <summary>
/// Default implementation of <see cref="IApiKeyAdministrationService"/> using MongoDB storage.
/// </summary>
public class ApiKeyAdministrationService : IApiKeyAdministrationService
{
    private const string VerificationCacheKeyPrefix = "Tharga.Team.ApiKeyVerified:";
    private const int LegacyPrefixLength = 8;
    private const int LookupValueBytes = 16;

    private readonly IApiKeyRepository _repository;
    private readonly IApiKeyService _apiKeyService;
    private readonly ILogger<ApiKeyAdministrationService> _logger;
    private readonly Tharga.Team.ApiKeyOptions _options;
    private readonly IMemoryCache _verificationCache;

    /// <summary>
    /// Creates a new instance using the specified repository and key hashing service. The cache remembers
    /// successful verifications for <see cref="Tharga.Team.ApiKeyOptions.VerificationCacheDuration"/>; without
    /// one, every request is verified.
    /// </summary>
    public ApiKeyAdministrationService(IApiKeyRepository repository, IApiKeyService apiKeyService, IOptions<Tharga.Team.ApiKeyOptions> options = null, ILogger<ApiKeyAdministrationService> logger = null, IMemoryCache verificationCache = null)
    {
        _repository = repository;
        _apiKeyService = apiKeyService;
        _logger = logger;
        _options = options?.Value ?? new Tharga.Team.ApiKeyOptions();
        _verificationCache = verificationCache;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Candidates are narrowed by the key's lookup value, then by the legacy prefix, then to keys stored
    /// without either; a key found by the last two is moved to its lookup value, so it is one candidate from
    /// then on (Tharga/Team#387).
    /// </remarks>
    public async Task<IApiKey> GetByApiKeyAsync(string apiKey)
    {
        if (string.IsNullOrEmpty(apiKey)) return null;

        var digest = Digest(apiKey);
        var lookupValue = GetLookupValue(digest);
        var fingerprint = Convert.ToBase64String(digest);

        var item = await FindVerifiedAsync(lookupValue, apiKey, fingerprint);
        if (item == null)
        {
            var legacyPrefix = GetLegacyPrefix(apiKey);
            if (legacyPrefix != null)
                item = await FindVerifiedAsync(legacyPrefix, apiKey, fingerprint);
            item ??= await FindVerifiedAsync(null, apiKey, fingerprint);

            if (item != null)
                await MoveToLookupValueAsync(item, lookupValue);
        }

        if (item?.ExpiryDate != null && item.ExpiryDate < DateTime.UtcNow)
            return null;

        if (item != null)
            await TouchLastUsedAsync(item);

        return item;
    }

    /// <summary>
    /// The first candidate stored under <paramref name="prefix"/> that the key verifies against. Rows with the
    /// identical hash are duplicates (Tharga/Team#64): they are logged, and cost no further verification.
    /// </summary>
    private async Task<ApiKeyEntity> FindVerifiedAsync(string prefix, string apiKey, string fingerprint)
    {
        var candidates = await _repository.GetByPrefixAsync(prefix).ToArrayAsync();
        var verified = candidates.FirstOrDefault(x => IsVerified(apiKey, fingerprint, x.ApiKeyHash));
        if (verified == null) return null;

        return candidates.PickOneOrDefault(x => x.ApiKeyHash == verified.ApiKeyHash, _logger, $"ApiKey verify prefix={prefix ?? "none"}");
    }

    /// <summary>
    /// Whether the key matches the stored hash, remembering a match so the next request skips PBKDF2. A match
    /// stays true for as long as the hash is stored, so the cache needs no eviction: a refresh stores a new hash.
    /// </summary>
    private bool IsVerified(string apiKey, string fingerprint, string apiKeyHash)
    {
        var cacheKey = VerificationCacheKeyPrefix + fingerprint;
        var duration = _options.VerificationCacheDuration;
        var useCache = _verificationCache != null && duration > TimeSpan.Zero;

        if (useCache && _verificationCache.TryGetValue(cacheKey, out string verifiedHash) && verifiedHash == apiKeyHash)
            return true;

        if (!_apiKeyService.Verify(apiKey, apiKeyHash))
            return false;

        if (useCache)
            _verificationCache.Set(cacheKey, apiKeyHash, new MemoryCacheEntryOptions { SlidingExpiration = duration, Size = 1 });

        return true;
    }

    /// <summary>
    /// Stores the key's lookup value in place of its legacy prefix. Best-effort, like
    /// <see cref="TouchLastUsedAsync"/>: the key was verified, and the next request can do this again.
    /// </summary>
    private async Task MoveToLookupValueAsync(ApiKeyEntity item, string lookupValue)
    {
        try
        {
            await _repository.SetPrefixAsync(item.Key, lookupValue);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to store the lookup value for API key {Key}.", item.Key);
        }
    }

    /// <summary>
    /// Stamps the key's "last used" timestamp, throttled by <see cref="ApiKeyOptions.LastUsedThrottle"/>
    /// so a busy key isn't written on every request. Best-effort: a failure here must never break
    /// authentication, so it is swallowed (and logged) rather than propagated.
    /// </summary>
    private async Task TouchLastUsedAsync(ApiKeyEntity item)
    {
        var now = DateTime.UtcNow;
        var throttle = _options.LastUsedThrottle;
        if (throttle > TimeSpan.Zero && item.LastUsedAt.HasValue && now - item.LastUsedAt.Value < throttle)
            return;

        try
        {
            await _repository.SetLastUsedAsync(item.Key, now);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to update LastUsedAt for API key {Key}.", item.Key);
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<IApiKey> GetKeysAsync(string teamKey)
    {
        await _repository.PurgeExpiredAsync();

        var count = 0;
        await foreach (var item in _repository.GetAsync())
        {
            if (item.TeamKey != teamKey) continue;
            count++;
            yield return item;
        }

        if (_options.AdvancedMode) yield break;

        for (var i = count; i < _options.AutoKeyCount; i++)
        {
            var name = IntegerExtensions.GetNameForNumber(i + 1);
            var expiryDate = GetDefaultExpiryDate();
            var entity = BuildKey(teamKey, name, [], AccessLevel.User, null, null, expiryDate, createdBy: null);
            var created = await _repository.AddAsync(entity);

            if (_options.AutoLockKeys)
            {
                await _repository.LockKeyAsync(created.Key);
                created = created with { ApiKey = null };
            }

            yield return created;
        }
    }

    /// <inheritdoc />
    public Task<IApiKey> CreateKeyAsync(string teamKey, string name, AccessLevel accessLevel, string[] roles = null, string[] scopeOverrides = null, DateTime? expiryDate = null, IReadOnlyList<Tag> tags = null, string createdBy = null, string ownerMemberKey = null)
        => CreateKeyAsync(teamKey, name, accessLevel, roles, scopeOverrides, expiryDate, tags, createdBy, ownerMemberKey, createdByMemberKey: null);

    /// <inheritdoc />
    public async Task<IApiKey> CreateKeyAsync(string teamKey, string name, AccessLevel accessLevel, string[] roles, string[] scopeOverrides, DateTime? expiryDate, IReadOnlyList<Tag> tags, string createdBy, string ownerMemberKey, string createdByMemberKey)
    {
        expiryDate ??= GetDefaultExpiryDate();

        if (_options.MaxExpiryDays.HasValue && expiryDate.HasValue)
        {
            var maxDate = DateTime.UtcNow.AddDays(_options.MaxExpiryDays.Value);
            if (expiryDate > maxDate)
                throw new InvalidOperationException($"Expiry date cannot exceed {_options.MaxExpiryDays} days from now.");
        }

        var entity = BuildKey(teamKey, name, tags, accessLevel, roles, scopeOverrides, expiryDate, createdBy, ownerMemberKey, createdByMemberKey: createdByMemberKey);
        var created = await _repository.AddAsync(entity);

        if (_options.AutoLockKeys)
            await _repository.LockKeyAsync(created.Key);

        return created;
    }

    /// <inheritdoc />
    public async Task<IApiKey> RefreshKeyAsync(string teamKey, string key)
    {
        var item = await _repository.GetAsync(key);
        VerifyTeamOwnership(item, teamKey);
        var refreshed = BuildKey(teamKey, item.Name, item.Tags, item.AccessLevel ?? AccessLevel.Administrator, item.Roles, item.ScopeOverrides, item.ExpiryDate, item.CreatedBy, item.OwnerMemberKey, item.DisabledAt, item.DisabledBy, item.CreatedByMemberKey);
        await _repository.UpdateAsync(key, refreshed);

        if (_options.AutoLockKeys)
            await _repository.LockKeyAsync(key);

        return refreshed;
    }

    /// <inheritdoc />
    public async Task LockKeyAsync(string teamKey, string key)
    {
        var item = await _repository.GetAsync(key);
        VerifyTeamOwnership(item, teamKey);
        await _repository.LockKeyAsync(key);
    }

    /// <inheritdoc />
    public async Task SetKeyDisabledAsync(string teamKey, string key, bool disabled, string actor = null)
    {
        var item = await _repository.GetAsync(key);
        VerifyTeamOwnership(item, teamKey);
        await _repository.SetDisabledAsync(key, disabled ? DateTime.UtcNow : null, disabled ? actor : null);
    }

    /// <inheritdoc />
    public async Task DeleteKeyAsync(string teamKey, string key)
    {
        var item = await _repository.GetAsync(key);
        VerifyTeamOwnership(item, teamKey);
        await _repository.DeleteAsync(key);
    }

    /// <inheritdoc />
    public async Task SetScopeOverridesAsync(string teamKey, string key, string[] scopes)
    {
        var item = await _repository.GetAsync(key);
        VerifyTeamOwnership(item, teamKey);
        var normalised = scopes is { Length: > 0 } ? scopes : null;
        var updated = item with { ScopeOverrides = normalised };
        await _repository.UpdateAsync(key, updated);
    }

    public async Task SetRolesAsync(string teamKey, string key, string[] roles)
    {
        var item = await _repository.GetAsync(key);
        VerifyTeamOwnership(item, teamKey);
        var normalised = roles is { Length: > 0 } ? roles : null;
        var updated = item with { Roles = normalised };
        await _repository.UpdateAsync(key, updated);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<IApiKey> GetSystemKeysAsync()
    {
        await _repository.PurgeExpiredAsync();

        await foreach (var item in _repository.GetAsync())
        {
            if (item.TeamKey != null) continue;
            yield return item;
        }
    }

    /// <inheritdoc />
    public Task<IApiKey> CreateSystemKeyAsync(string name, string[] scopes, DateTime? expiryDate = null, string createdBy = null)
        => AddSystemKeyAsync(name, scopes, expiryDate, createdBy, ownerUserKey: null);

    /// <inheritdoc />
    public Task<IApiKey> CreatePersonalSystemKeyAsync(string name, string[] scopes, string ownerUserKey, DateTime? expiryDate = null, string createdBy = null)
    {
        if (string.IsNullOrEmpty(ownerUserKey))
            throw new ArgumentException("A personal system key needs an owner.", nameof(ownerUserKey));

        return AddSystemKeyAsync(name, scopes, expiryDate, createdBy, ownerUserKey);
    }

    private async Task<IApiKey> AddSystemKeyAsync(string name, string[] scopes, DateTime? expiryDate, string createdBy, string ownerUserKey)
    {
        expiryDate ??= GetDefaultExpiryDate();

        if (_options.MaxExpiryDays.HasValue && expiryDate.HasValue)
        {
            var maxDate = DateTime.UtcNow.AddDays(_options.MaxExpiryDays.Value);
            if (expiryDate > maxDate)
                throw new InvalidOperationException($"Expiry date cannot exceed {_options.MaxExpiryDays} days from now.");
        }

        var entity = BuildSystemKey(name, scopes ?? Array.Empty<string>(), expiryDate, createdBy, ownerUserKey);
        var created = await _repository.AddAsync(entity);

        if (_options.AutoLockKeys)
            await _repository.LockKeyAsync(created.Key);

        return created;
    }

    /// <remarks>Replaces only the scopes: the key's value, name, expiry, owner and disabled state are the stored ones, so a client using the key goes on working.</remarks>
    public async Task SetSystemKeyScopesAsync(string key, string[] scopes)
    {
        var item = await _repository.GetAsync(key);
        VerifySystemKey(item);
        var normalised = (scopes ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        await _repository.UpdateAsync(key, item with { SystemScopes = normalised });
    }

    /// <inheritdoc />
    public async Task<IApiKey> RefreshSystemKeyAsync(string key)
    {
        var item = await _repository.GetAsync(key);
        VerifySystemKey(item);
        var refreshed = BuildSystemKey(item.Name, item.SystemScopes ?? Array.Empty<string>(), item.ExpiryDate, item.CreatedBy, item.OwnerMemberKey, item.DisabledAt, item.DisabledBy);
        await _repository.UpdateAsync(key, refreshed);

        if (_options.AutoLockKeys)
            await _repository.LockKeyAsync(key);

        return refreshed;
    }

    /// <inheritdoc />
    public async Task LockSystemKeyAsync(string key)
    {
        var item = await _repository.GetAsync(key);
        VerifySystemKey(item);
        await _repository.LockKeyAsync(key);
    }

    /// <inheritdoc />
    public async Task SetSystemKeyDisabledAsync(string key, bool disabled, string actor = null)
    {
        var item = await _repository.GetAsync(key);
        VerifySystemKey(item);
        await _repository.SetDisabledAsync(key, disabled ? DateTime.UtcNow : null, disabled ? actor : null);
    }

    /// <inheritdoc />
    public async Task DeleteSystemKeyAsync(string key)
    {
        var item = await _repository.GetAsync(key);
        VerifySystemKey(item);
        await _repository.DeleteAsync(key);
    }

    private static void VerifyTeamOwnership(ApiKeyEntity item, string teamKey)
    {
        if (item.TeamKey == null)
            throw new UnauthorizedAccessException("This is a system key; use the system-key methods.");
        if (item.TeamKey != teamKey)
            throw new UnauthorizedAccessException($"API key does not belong to team '{teamKey}'.");
    }

    private static void VerifySystemKey(ApiKeyEntity item)
    {
        if (item.TeamKey != null)
            throw new UnauthorizedAccessException("This is a team key; use the team-scoped methods.");
    }

    private DateTime? GetDefaultExpiryDate()
    {
        return _options.MaxExpiryDays.HasValue
            ? DateTime.UtcNow.AddDays(_options.MaxExpiryDays.Value)
            : null;
    }

    private string GenerateSecret()
    {
        var min = _options.MinKeyLength;
        var max = _options.MaxKeyLength ?? min; // null = fixed length at MinKeyLength
        if (max < min)
            throw new InvalidOperationException($"ApiKeyOptions.MaxKeyLength ({max}) must be greater than or equal to MinKeyLength ({min}).");
        return StringExtension.GetRandomString(min, max);
    }

    // disabledAt/disabledBy are carried forward on a refresh. A refresh mints a new secret; it is not a
    // decision to trust the key again, so a disabled key stays disabled until someone explicitly enables
    // it. Dropping them here is how the remedy for a compromise would silently undo the containment —
    // and this builder rebuilds from a fixed field list, so any state not named is lost without a word.
    // The creator is carried forward too: a refresh mints a new secret, it does not make whoever refreshed the key its creator.
    private ApiKeyEntity BuildKey(string teamKey, string name, IReadOnlyList<Tag> tags, AccessLevel accessLevel, string[] roles, string[] scopeOverrides, DateTime? expiryDate, string createdBy, string ownerMemberKey = null, DateTime? disabledAt = null, string disabledBy = null, string createdByMemberKey = null)
    {
        var apiKey = _apiKeyService.BuildApiKey(teamKey, GenerateSecret);
        var encryptedApiKey = _apiKeyService.Encrypt(apiKey);
        return new ApiKeyEntity
        {
            Id = ObjectId.GenerateNewId(),
            Key = Guid.NewGuid().ToString(),
            Name = name,
            ApiKey = apiKey,
            ApiKeyPrefix = GetLookupValue(apiKey),
            TeamKey = teamKey,
            Tags = tags,
            ApiKeyHash = encryptedApiKey,
            AccessLevel = accessLevel,
            Roles = roles,
            ScopeOverrides = scopeOverrides,
            ExpiryDate = expiryDate,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = createdBy,
            CreatedByMemberKey = createdByMemberKey,
            OwnerMemberKey = ownerMemberKey,
            DisabledAt = disabledAt,
            DisabledBy = disabledBy,
        };
    }

    // The owner is carried forward on a refresh for the same reason as the disabled state above: this
    // builder rebuilds from a fixed field list, and a personal key that lost its owner here would become a
    // shared key, visible and usable by everyone who manages system keys.
    private ApiKeyEntity BuildSystemKey(string name, string[] scopes, DateTime? expiryDate, string createdBy, string ownerUserKey = null, DateTime? disabledAt = null, string disabledBy = null)
    {
        var apiKey = _apiKeyService.BuildApiKey("system", GenerateSecret);
        var encryptedApiKey = _apiKeyService.Encrypt(apiKey);
        return new ApiKeyEntity
        {
            Id = ObjectId.GenerateNewId(),
            Key = Guid.NewGuid().ToString(),
            Name = name,
            ApiKey = apiKey,
            ApiKeyPrefix = GetLookupValue(apiKey),
            TeamKey = null,
            ApiKeyHash = encryptedApiKey,
            SystemScopes = scopes,
            ExpiryDate = expiryDate,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = createdBy,
            OwnerMemberKey = ownerUserKey,
            DisabledAt = disabledAt,
            DisabledBy = disabledBy,
        };
    }

    private static byte[] Digest(string apiKey)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes(apiKey));
    }

    /// <summary>
    /// The first bytes of the key's SHA-256, as hex: one candidate per lookup, and never equal to a legacy
    /// prefix, since the lengths differ. A fast hash beside the PBKDF2 one is safe only because every secret is
    /// at least <see cref="Tharga.Team.ApiKeyOptions.KeyLengthFloor"/> random characters (≈143 bits).
    /// </summary>
    private static string GetLookupValue(byte[] digest)
    {
        return Convert.ToHexStringLower(digest, 0, LookupValueBytes);
    }

    private static string GetLookupValue(string apiKey)
    {
        return GetLookupValue(Digest(apiKey));
    }

    private static string GetLegacyPrefix(string apiKey)
    {
        return apiKey.Length >= LegacyPrefixLength ? apiKey[..LegacyPrefixLength] : null;
    }
}
