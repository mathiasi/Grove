// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.CommandPalette.Extensions;

namespace Grove;

[Guid("946771FE-3CD1-49A7-B46A-35F7B8CDCDCF")]
public sealed partial class GroveExtension : IExtension, IDisposable
{
    private readonly ManualResetEvent _extensionDisposedEvent;

    private readonly GroveCommandsProvider _provider = new();

    private int _providerRequests;

    public GroveExtension(ManualResetEvent extensionDisposedEvent)
    {
        this._extensionDisposedEvent = extensionDisposedEvent;
        Grove.Core.GroveLog.Write($"Extension started (process {Environment.ProcessId})");
    }

    public object? GetProvider(ProviderType providerType)
    {
        // Each host-side copy of the extension asks once; more than one request means duplicated rows.
        Grove.Core.GroveLog.Write($"Command Palette requested the {providerType} provider (request {Interlocked.Increment(ref _providerRequests)})");
        return providerType switch
        {
            ProviderType.Commands => _provider,
            _ => null,
        };
    }

    public void Dispose()
    {
        Grove.Core.GroveLog.Write("Extension disposed by Command Palette");
        this._extensionDisposedEvent.Set();
    }
}
