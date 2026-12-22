using System;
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
    private readonly HashSet<string> _clientIds = new(StringComparer.Ordinal);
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
            lock (provider._clientIds)
                provider._clientIds.Add(id);
            return id;
        }, this);

        return _httpClientCache.Get(clientId, accessToken, static token => new HttpClientOptions
        {
            BaseAddress = _prodBaseUrl,
            DefaultRequestHeaders = new Dictionary<string, string>
            {
                {"Authorization", "Bearer " + token},
            }
        }, cancellationToken);
    }

    private string[] SnapshotClientIds()
    {
        lock (_clientIds)
        {
            if (_clientIds.Count == 0)
                return [];

            var ids = new string[_clientIds.Count];
            _clientIds.CopyTo(ids);
            return ids;
        }
    }

    public void Dispose()
    {
        foreach (string clientId in SnapshotClientIds())
        {
            _httpClientCache.RemoveSync(clientId);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (string clientId in SnapshotClientIds())
        {
            await _httpClientCache.Remove(clientId);
        }
    }
}
