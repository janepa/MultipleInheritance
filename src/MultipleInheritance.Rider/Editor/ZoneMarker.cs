using JetBrains.Application.BuildScript.Application.Zones;
using JetBrains.ReSharper.Feature.Services;

namespace MultipleInheritance.Rider.Editor;

/// <summary>Only where code is edited: InspectCode, which only reports errors, leaves this namespace out.</summary>
[ZoneMarker]
public sealed class ZoneMarker : IRequire<ICodeEditingZone>;
