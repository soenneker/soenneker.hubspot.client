using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Dtos.HttpClientOptions;
using Soenneker.Extensions.Configuration;
using Soenneker.Hashing.XxHash;
using Soenneker.HubSpot.Client.Abstract;
using Soenneker.Utils.HttpClientCache.Abstract;

namespace Soenneker.HubSpot.Client;

/// <inheritdoc cref="IHubSpotClientUtil" />
public sealed class HubSpotClientUtil : IHubSpotClientUtil
{
    private readonly IHttpClientCache _httpClientCache;
    private readonly IConfiguration _configuration;
    private readonly ConditionalWeakTable<string, string> _lookups = new();
    private readonly ConcurrentDictionary<string, byte> _clientIds = new();
    private readonly string _cachePrefix = $"{nameof(HubSpotClientUtil)}:{Guid.NewGuid():N}";

    private static readonly Uri _prodBaseUrl = new("https://api.hubapi.com/");

    public HubSpotClientUtil(IHttpClientCache httpClientCache, IConfiguration config)
    {
        _httpClientCache = httpClientCache;
        _configuration = config;
    }

    public ValueTask<HttpClient> Get(CancellationToken cancellationToken = default)
    {
        return Get(_configuration.GetStringStrict("HubSpot:Token"), cancellationToken);
    }

    public ValueTask<HttpClient> Get(string accessToken, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        string clientId = _lookups.GetOrAdd(accessToken, static (key, provider) =>
        {
            string id = $"{provider._cachePrefix}:{XxHash3Util.Hash(key)}";
            provider._clientIds.TryAdd(id, 0);
            return id;
        }, this);

        return _httpClientCache.Get(clientId, accessToken, static token => new HttpClientOptions
        {
            BaseAddress = _prodBaseUrl,
            DefaultRequestHeaders = new Dictionary<string, string>
            {
                {"Authorization", $"Bearer {token}"},
            }
        }, cancellationToken);
    }

    public void Dispose()
    {
        foreach (string clientId in _clientIds.Keys)
        {
            _httpClientCache.RemoveSync(clientId);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (string clientId in _clientIds.Keys)
        {
            await _httpClientCache.Remove(clientId);
        }
    }
}
