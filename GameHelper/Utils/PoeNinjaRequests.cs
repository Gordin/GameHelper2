// <copyright file="PoeNinjaRequests.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Utils
{
    using System;
    using System.Net;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>Shares poe.ninja request pacing and rate limits across plugins.</summary>
    public static class PoeNinjaRequests
    {
        private static readonly SemaphoreSlim Gate = new(1, 1);
        private static DateTimeOffset nextRequest;
        private static long retryAtUtcTicks;
        private static int fallbackMinutes = 1;

        public static DateTimeOffset RetryAt => new(Interlocked.Read(ref retryAtUtcTicks), TimeSpan.Zero);

        /// <summary>Returns null when poe.ninja asks clients to back off. The caller owns any response.</summary>
        public static async Task<HttpResponseMessage?> GetAsync(HttpClient client, string url, CancellationToken token = default)
        {
            await Gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (DateTimeOffset.UtcNow < RetryAt) return null;
                var delay = nextRequest - DateTimeOffset.UtcNow;
                if (delay > TimeSpan.Zero) await Task.Delay(delay, token).ConfigureAwait(false);

                nextRequest = DateTimeOffset.UtcNow.AddSeconds(1);
                var response = await client.GetAsync(url, token).ConfigureAwait(false);
                if (response.StatusCode != HttpStatusCode.TooManyRequests)
                {
                    if (response.IsSuccessStatusCode) fallbackMinutes = 1;
                    return response;
                }

                using (response)
                {
                    var now = DateTimeOffset.UtcNow;
                    var retry = response.Headers.RetryAfter;
                    var delayUntil = retry?.Date ?? now.Add(retry?.Delta ?? TimeSpan.FromMinutes(fallbackMinutes));
                    if (delayUntil <= now) delayUntil = now.AddSeconds(1);
                    Interlocked.Exchange(ref retryAtUtcTicks, delayUntil.UtcTicks);
                    fallbackMinutes = Math.Min(30, fallbackMinutes * 2);
                }

                return null;
            }
            finally
            {
                Gate.Release();
            }
        }
    }
}
