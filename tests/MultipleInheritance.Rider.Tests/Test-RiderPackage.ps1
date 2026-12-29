<#
.SYNOPSIS
  Tests what the NuGet package does in builds that JetBrains Rider runs. Needs no Rider: it sets the variables Rider sets.

.DESCRIPTION
  Packs the package and builds a small solution (a library that uses the package, and an application that only references
  the library) as Visual Studio or 'dotnet build' does, as Rider does without the plugin, and as Rider does with it.
  In some cases the application gets the library as a NuGet package, like someone who doesn't know this package.
  The plugin in this package is only a manifest, and the folders of Rider are in the test's folder.
#>
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$work = Join-Path $repo 'artifacts/rider-package-tests'
$version = '0.0.0-test.' + (Get-Date -Format 'yyyyMMddHHmmss')
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$feed = New-Item -ItemType Directory "$work/feed"

# The plugin as BuildRiderPlugin packs it, without the assemblies.
$id = 'org.janepa.multipleinheritance'
New-Item -ItemType Directory "$work/jar/META-INF", "$work/zip/MultipleInheritance/lib" | Out-Null
"<idea-plugin><id>$id</id><version>$version</version><idea-version since-build='263' /></idea-plugin>" | Set-Content "$work/jar/META-INF/plugin.xml"
Add-Type -AssemblyName System.IO.Compression.FileSystem
# Not Compress-Archive: in Windows PowerShell, it separates folders with '\' instead of '/', and doesn't write a .jar.
Add-Type -ReferencedAssemblies System.IO.Compression, System.IO.Compression.FileSystem -TypeDefinition @'
using System.IO;
using System.IO.Compression;

public static class Zip
{
    public static void Create(string folder, string file)
    {
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            foreach (string f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                ZipFileExtensions.CreateEntryFromFile(zip, f, f.Substring(folder.Length + 1).Replace('\\', '/'));
            }
        }
    }
}
'@
[Zip]::Create((Resolve-Path "$work/jar").Path, "$work/zip/MultipleInheritance/lib/MultipleInheritance.Rider.jar")
$plugin = Join-Path $work "MultipleInheritance.Rider.$version.zip"
[Zip]::Create((Resolve-Path "$work/zip").Path, $plugin)

$output = dotnet pack "$repo/src/MultipleInheritance.Package" -c Release -o $feed "-p:Version=$version" "-p:RiderPlugin=$plugin" -v q -nologo
if ($LASTEXITCODE -ne 0) { $output | Out-Host; throw 'Packing the NuGet package failed.' }

$rider = @{ JETBRAINS_RESTORE_DESIGN_TIME_BUILD = 'true' }
$active = $rider + @{ MultipleInheritanceRiderPlugin = 'true' }
$cases = @(
    @{ Name = 'NotRider'; Variables = @{}; Fails = $false; Added = $false }
    @{ Name = 'RiderWithoutPlugin'; Variables = $rider; Fails = $true; Added = $true }
    @{ Name = 'RiderWithPlugin'; Variables = $active + @{ MultipleInheritanceRiderPluginVersion = $version }; Fails = $false; Added = $false }
    @{ Name = 'RiderWithOldPlugin'; Variables = $active + @{ MultipleInheritanceRiderPluginVersion = '0.0.0-old' }; Fails = $false; Added = $true; Says = 'Restart Rider to use it' }
    @{ Name = 'RiderLoadsProjects'; Variables = $rider; Properties = @('-p:DesignTimeBuild=true', '-t:ResolveReferences'); Fails = $false; Added = $true }
    @{ Name = 'RiderCheckOff'; Variables = $rider; Properties = @('-p:MultipleInheritanceRiderCheck=false'); Fails = $false; Added = $false }
    @{ Name = 'RiderPluginDisabled'; Variables = $rider; Disabled = $true; Fails = $true; Added = $false; Says = 'disabled in Rider' }
    @{ Name = 'RiderWithLibrary'; Variables = $rider; Library = $true; Fails = $false; Added = $false }
    @{ Name = 'RiderWithLibraryOptIn'; Variables = $rider; Library = $true; OptIn = $true; Fails = $true; Added = $true }
    @{ Name = 'RiderWithLibraryCheckOff'; Variables = $rider; Library = $true; OptIn = $true; Properties = @('-p:MultipleInheritanceRiderCheck=false'); Fails = $false; Added = $false }
)

$build = {
    param($case, $work, $feed, $version, $id)
    $folder = "$work/$($case.Name)"
    New-Item -ItemType Directory "$folder/Lib/buildTransitive", "$folder/App", "$folder/feed" | Out-Null
    '<Project />' | Set-Content "$folder/Directory.Build.props", "$folder/Directory.Build.targets", "$folder/Directory.Packages.props"
    @"
<configuration>
  <packageSources><clear /><add key="feed" value="$feed" /><add key="libraries" value="$folder/feed" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>
  <config><add key="globalPackagesFolder" value="$folder/packages" /></config>
</configuration>
"@ | Set-Content "$folder/nuget.config"
    $settings = '<PropertyGroup><TargetFramework>net11.0</TargetFramework><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>'
    "<Project Sdk=`"Microsoft.NET.Sdk`">$settings</PropertyGroup><ItemGroup><PackageReference Include=`"MultipleInheritance`" Version=`"$version`" /></ItemGroup></Project>" | Set-Content "$folder/Lib/Lib.csproj"
    "<Project Sdk=`"Microsoft.NET.Sdk`">$settings<OutputType>Exe</OutputType></PropertyGroup><ItemGroup><ProjectReference Include=`"../Lib/Lib.csproj`" /></ItemGroup></Project>" | Set-Content "$folder/App/App.csproj"
    'public class Car { public int Gear; } public class Boat { public int Draft; } public partial class Amphibian : Car, Boat { }' | Set-Content "$folder/Lib/Lib.cs"
    'Car car = new Amphibian { Gear = 1, Draft = 2 }; System.Console.WriteLine(car is Boat { Draft: 2 });' | Set-Content "$folder/App/App.cs"
    '<Solution><Project Path="App/App.csproj" /><Project Path="Lib/Lib.csproj" /></Solution>' | Set-Content "$folder/My App.slnx"
    New-Item -ItemType Directory "$folder/Rider/lib/ReSharperHost", "$folder/Rider/config" | Out-Null
    '{ "dataDirectoryName": "Rider2026.3", "buildNumber": "263.9005.99" }' | Set-Content "$folder/Rider/product-info.json"
    "idea.config.path=$folder/Rider/config".Replace('\', '/') | Set-Content "$folder/Rider/my.properties"
    if ($case.Disabled) { $id | Set-Content "$folder/Rider/config/disabled_plugins.txt" }
    $env:RIDER_BIN_DIR = "$folder/Rider/lib/ReSharperHost"
    $env:RIDER_PROPERTIES = "$folder/Rider/my.properties"

    $built = "$folder/My App.slnx"
    if ($case.Library) {
        if ($case.OptIn) {
            # As the README tells library authors.
            '<Project><PropertyGroup><MultipleInheritanceAddRiderPlugin>true</MultipleInheritanceAddRiderPlugin></PropertyGroup></Project>' | Set-Content "$folder/Lib/buildTransitive/Lib.props"
            (Get-Content "$folder/Lib/Lib.csproj" -Raw).Replace('</ItemGroup>', '<None Include="buildTransitive/Lib.props" Pack="true" PackagePath="buildTransitive/" /></ItemGroup>') | Set-Content "$folder/Lib/Lib.csproj"
        }

        dotnet pack "$folder/Lib/Lib.csproj" -o "$folder/feed" -nologo -nodeReuse:false | Out-Null
        (Get-Content "$folder/App/App.csproj" -Raw).Replace('<ProjectReference Include="../Lib/Lib.csproj" />', '<PackageReference Include="Lib" Version="1.0.0" />') | Set-Content "$folder/App/App.csproj"
        $built = "$folder/App/App.csproj"
    }

    foreach ($name in 'JETBRAINS_RESTORE_DESIGN_TIME_BUILD', 'MultipleInheritanceRiderPlugin', 'MultipleInheritanceRiderPluginVersion') {
        [Environment]::SetEnvironmentVariable($name, $case.Variables[$name])
    }

    # No node reuse: a build node keeps the environment it was started with.
    $restore = dotnet restore $built 2>&1 | ForEach-Object { "$_" }
    $restored = $LASTEXITCODE -eq 0
    $log = dotnet build $built --no-restore -nologo -nodeReuse:false @($case.Properties | Where-Object { $_ }) 2>&1 | ForEach-Object { "$_" }
    $failed = $LASTEXITCODE -ne 0
    $added = Test-Path "$folder/Rider/config/plugins/MultipleInheritance-$version/lib/MultipleInheritance.Rider.jar"
    $asks = Test-Path "$folder/Rider/config/alien_plugins.txt"

    $wrong = @(
        if (-not $restored) { 'restore failed' }
        if ($failed -ne $case.Fails) { "build failed: $failed" }
        $errors = @($log | Where-Object { $_ -match ': error (\w+):' } | ForEach-Object { $null = $_ -match ': error (\w+):'; $Matches[1] } | Sort-Object -Unique)
        if ("$errors" -ne $(if ($case.Fails) { 'MIW008' } else { '' })) { "errors: $errors" }
        if ($added -ne $case.Added) { "plugin added: $added" }
        if ($asks -ne ($case.Added -and -not $case.Variables.MultipleInheritanceRiderPlugin)) { "Rider will ask: $asks" }
        if ($case.Says -and "$log" -notmatch $case.Says) { "doesn't say: $($case.Says)" }
        if (Test-Path "$folder/.idea") { '.idea was created' }
        if (-not $case.Fails -and "$($case.Properties)" -notmatch 'DesignTimeBuild') {
            $printed = dotnet "$folder/App/bin/Debug/net11.0/App.dll" 2>&1
            if ("$printed" -ne 'True') { "the application printed: $printed" }
        }
    )
    [pscustomobject]@{ Name = $case.Name; Wrong = $wrong; Log = @($restore) + $log }
}

$jobs = foreach ($case in $cases) { Start-Job $build -ArgumentList $case, $work, $feed.FullName, $version, $id }
$results = $jobs | Wait-Job | Receive-Job
$jobs | Remove-Job
foreach ($result in $results) {
    '{0,-24} {1}' -f $result.Name, $(if ($result.Wrong) { $result.Wrong -join '; ' } else { 'as expected' })
    if ($result.Wrong) { $result.Log | Select-Object -Last 25 | ForEach-Object { "    $_" } }
}

if (@($results).Count -ne $cases.Count -or ($results | Where-Object { $_.Wrong })) { throw 'Not as expected.' }
