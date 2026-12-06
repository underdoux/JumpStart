using System;
using JumpStart.BackgroundJobs;
using JumpStart.Configuration;
using JumpStart.Core.Interfaces;
using JumpStart.Health;
using JumpStart.Storage;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace JumpStart;

/// <summary>
/// Registers Jump Start services with Jellyfin's dependency injection container.
/// </summary>
public class ServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        ArgumentNullException.ThrowIfNull(serviceCollection);

        serviceCollection.TryAddSingleton(TimeProvider.System);
        serviceCollection.AddSingleton(sp => JumpStartPaths.FromApplicationPaths(sp.GetRequiredService<IApplicationPaths>()));
        serviceCollection.AddSingleton<IPluginConfigurationAccessor, PluginConfigurationAccessor>();
        serviceCollection.AddSingleton<PluginHealth>();
        serviceCollection.AddSingleton<IJumpStartDatabase, JumpStartDatabase>();
        serviceCollection.AddSingleton<ISecretStore, FileSecretStore>();
        serviceCollection.AddHostedService<StartupService>();
    }
}
