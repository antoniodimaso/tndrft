using Xunit;
using tndrft.Extensibility.Loading;
using tndrft.Plugin.SDK;
using tndrft.Plugin.UI.Contracts;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace tndrft.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    [Fact]
    public void PluginAssemblySharingUsesExplicitRootsInsteadOfProductPrefixes()
    {
        var policy = PluginAssemblySharingPolicy.CreateForSharedAssemblyClosure(
            typeof(IPluginContributionProvider).Assembly,
            typeof(IPluginUiContributionProvider).Assembly,
            typeof(AvaloniaXamlLoader).Assembly,
            typeof(NativeWebView).Assembly);

        Xunit.Assert.True(policy.IsShared(typeof(IPluginContributionProvider).Assembly.GetName()));
        Xunit.Assert.True(policy.IsShared(typeof(IPluginUiContributionProvider).Assembly.GetName()));
        Xunit.Assert.True(policy.IsShared(new System.Reflection.AssemblyName("Avalonia.Markup")));
        Xunit.Assert.True(policy.IsShared(typeof(NativeWebView).Assembly.GetName()));
        Xunit.Assert.False(policy.IsShared(new System.Reflection.AssemblyName("tndrft.Plugin.PrivateDependency")));
        Xunit.Assert.False(policy.IsShared(new System.Reflection.AssemblyName("RenamedProduct.Contracts")));
    }

    [Fact] public void ManifestBackedOrigin() => CheckExplicitOrigin();
    [Fact] public void RegistryCollisionsAndRollback() => CheckRegistryIsolation();
    [Fact] public void RegistryOrderingAndEditorProtection() => CheckRegistryValidation();
    [Fact] public void HostDoesNotReferenceConcretePlugins() => CheckHostPluginIsolation();
    [Fact] public void OpaquePluginDataRoundTrip() => CheckOpaqueDataRoundTrip();
    [Fact] public void FailedContentMigrationPreservesData() => CheckMigrationFailure();
    [Fact] public void PluginContentContractsHaveNoNativeAdapters() => CheckPluginContentContractBoundary();
    [Fact] public void PluginSdkHasOnlyTypedHostNeutralCapabilities() => CheckPluginSdkBoundary();
    [Fact] public void DictionaryIndexUsesCanonicalPluginPayloads() => CheckDictionarySdkIndex();
    [Fact] public void PluginRequirementInventory() => CheckPluginRequirements();
    [Fact] public Task ExternalPackageDiscovery() => CheckExternalPackageDiscovery();
    [Fact] public Task InvalidPluginPackagesAreIsolated() => CheckInvalidPluginPackages();
    [Fact] public Task PluginCompatibilityAndDisableSettings() => CheckPluginCompatibilityAndSettings();
    [Fact] public Task PluginInitializationRollback() => CheckPluginInitializationRollback();
    [Fact] public Task PluginInitializationIsBounded() => CheckPluginInitializationTimeout();
    [Fact] public Task PluginContextCapabilitiesAreDisposedOnce() => CheckPluginContextDisposal();
    [Fact] public Task MissingPluginAndDirectoryRecovery() => CheckPluginDirectoryRecovery();
    [Fact] public void LecternSdkStatePreservesExtensionsAndAssetBindings() => CheckLecternSdkStateBoundary();
}
