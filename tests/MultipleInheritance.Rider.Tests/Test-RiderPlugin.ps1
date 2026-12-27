<#
.SYNOPSIS
  Tests the Rider plugin on Rider's own C# engine, without Rider: JetBrains' InspectCode runs the same assemblies.

.DESCRIPTION
  Packs the NuGet package and the plugin, then checks the projects in this folder, which use the package as a user's
  project does. Every line marked '//! error' or '//! CS0184' must be reported, and nothing else. The C# compiler is held
  to the same marks, so Rider and the compiler have to agree, except where a mark says '(compiler only: why)' or
  '(Rider only: why)'. Two projects are generated: Programs has the valid code in the tests of MultipleInheritance.Tests/Programs,
  and ShippingCompany the large program in tests/ShippingCompany.

  Needs JetBrains.ReSharper.GlobalTools of the Rider version the plugin is for:
    dotnet tool install JetBrains.ReSharper.GlobalTools --version 2026.3.2 --tool-path <folder>

.PARAMETER ToolPath
  The folder of that tool (or any folder above JetBrains.CommandLine.Products.dll).

.PARAMETER RiderSdkPath
  What to compile the plugin against. Default: the installed Rider, or else InspectCode, which has the same assemblies.

.PARAMETER WithoutPlugin
  Shows what Rider reports without the plugin. The check then fails.
#>
param(
    [Parameter(Mandatory)] [string] $ToolPath,
    [string] $RiderSdkPath,
    [string[]] $Projects = @('Valid', 'Invalid', 'OptedOut', 'NoPackage', 'Programs', 'ShippingCompany'),
    [switch] $WithoutPlugin
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$work = Join-Path $repo 'artifacts/rider-tests'
$version = '0.0.0-test.' + (Get-Date -Format 'yyyyMMddHHmmss')
$engine = Get-ChildItem $ToolPath -Recurse -Filter JetBrains.CommandLine.Products.dll | Select-Object -First 1
if (-not $engine) { throw "JetBrains.CommandLine.Products.dll was not found in '$ToolPath'." }

function Invoke-Checked([string] $what, [scriptblock] $command) {
    $output = & $command
    if ($LASTEXITCODE -ne 0) { $output | Out-Host; throw "$what failed." }
}

# Fresh copies: the tests must not see the repository's own Directory.*.props, nor output of an earlier run.
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$feed = New-Item -ItemType Directory "$work/feed"
if (-not $RiderSdkPath -and -not (Test-Path "$env:ProgramW6432/JetBrains/JetBrains Rider *")) { $RiderSdkPath = $engine.DirectoryName }
$sdk = @(if ($RiderSdkPath) { "-p:RiderSdkPath=$RiderSdkPath" })
Invoke-Checked 'Packing the NuGet package' { dotnet pack "$repo/src/MultipleInheritance.Package" -c Release -o $feed "-p:Version=$version" -v q -nologo }
Invoke-Checked 'Building the plugin' { dotnet build "$repo/src/MultipleInheritance.Rider" -c Release -t:BuildRiderPlugin "-p:Version=$version" @sdk "-p:RiderPluginOutput=$feed/" -v q -nologo }
@"
<configuration>
  <packageSources><clear /><add key="feed" value="$feed" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>
  <config><add key="globalPackagesFolder" value="$work/packages" /></config>
</configuration>
"@ | Set-Content "$PSScriptRoot/nuget.config" -Encoding utf8

# The code that the unit tests compile and run, in one project: each test in a namespace of its own. Not those that expect a
# diagnostic ('Reports' instead of 'Runs' or 'Compiles'), nor those with directives that a namespace can't hold.
$programs = "$PSScriptRoot/Programs"
if (Test-Path $programs) { Remove-Item $programs -Recurse -Force }
New-Item -ItemType Directory $programs | Out-Null
$cases = "$repo/tests/MultipleInheritance.Tests/Programs"
$count = 0
foreach ($file in Get-ChildItem $cases -Filter *Tests.cs) {
    $text = (Get-Content $file.FullName -Raw -Encoding utf8).Replace("`r", '')
    $code = foreach ($test in [regex]::Matches($text, '(?s)public Task (\w+)\(\) => (?:Runs|Compiles)\(("{3,})\n(.*?)\n        \2\);')) {
        $name = $test.Groups[1].Value
        $body = $test.Groups[3].Value -replace '(?m)^ {8}', ''
        if ($body -match '(?m)^(#|extern|using|global|namespace [\w.]+;)') { continue }
        $count++
        "namespace $($file.BaseName).$name`n{`n$body`n}`n"
    }
    "using System.Text;`n" + ($code -join "`n") | Set-Content "$programs/$($file.BaseName).cs" -Encoding utf8
}
if (-not $count) { throw "Found no code in the tests of $cases." }
Copy-Item "$cases/Prelude.cs" $programs

# MI0023: Car and Boat in Prelude.cs are both a Vehicle on purpose. The unit tests ignore that too (ProgramTests.cs).
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <ImplicitUsings>enable</ImplicitUsings>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <NoWarn>$(NoWarn);MI0023</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <Using Include="MultipleInheritance" />
  </ItemGroup>
</Project>
'@ | Set-Content "$programs/Programs.csproj" -Encoding utf8

# The large program, as one project. There, an override of a 'protected internal' member has to repeat 'internal'.
$company = "$PSScriptRoot/ShippingCompany"
if (Test-Path $company) { Remove-Item $company -Recurse -Force }
New-Item -ItemType Directory $company | Out-Null
foreach ($part in 'Core', 'App') {
    $from = (Resolve-Path "$repo/tests/ShippingCompany/ShippingCompany.$part").Path
    foreach ($folder in @($from) + @(Get-ChildItem $from -Directory -Exclude bin, obj | ForEach-Object { $_.FullName })) {
        $to = "$company/$part" + $folder.Substring($from.Length)
        New-Item -ItemType Directory $to | Out-Null
        Copy-Item "$folder/*.cs" $to
    }
}
$iceBreaker = "$company/App/Vessels/IceBreaker.cs"
(Get-Content $iceBreaker -Raw -Encoding utf8).Replace('protected override double Speed', 'protected internal override double Speed') | Set-Content $iceBreaker -Encoding utf8
(Get-Content "$repo/tests/ShippingCompany/ShippingCompany.App/ShippingCompany.App.csproj") -notmatch 'ProjectReference' | Set-Content "$company/ShippingCompany.csproj" -Encoding utf8

$env:PackageUnderTest = $version
$check = {
    param($project, $root, $work, $engine, $feed, $version, $withoutPlugin, $assembliesToCompile)
    $env:PackageUnderTest = $version
    # Rider sets this variable for its builds; here the plain compiler is wanted.
    $env:JETBRAINS_RESTORE_DESIGN_TIME_BUILD = $null
    $csproj = "$root/$project/$project.csproj"
    $build = @(dotnet build $csproj -nologo --no-incremental 2>&1 | ForEach-Object { "$_" })
    if (Test-Path "$root/$project/Declarations.cs") {
        $build += dotnet build $csproj -nologo --no-incremental -p:WithoutDeclarations=true 2>&1 | ForEach-Object { "$_" }
    }
    # .NET as Rider runs it (see BackendEnvironment.java), and compiling often-called methods again at once: Rider gets to
    # that when it is idle, InspectCode hardly ever, and a patch must survive it.
    if ($env:OS -eq 'Windows_NT') { $env:DOTNET_ReadyToRunExcludeList = $assembliesToCompile }
    $env:DOTNET_TieredPGO = '0'
    $env:DOTNET_TC_CallCountingDelayMs = '0'
    $extension = if ($withoutPlugin) { @() } else { @("-x=MultipleInheritance.Rider/$version", "--source=$feed") }
    $log = dotnet exec $engine inspectcode $csproj --no-build --no-updates -f=Xml -e=WARNING -j=4 "--caches-home=$work/caches-$project" "-o=$work/$project.xml" @extension 2>&1 | ForEach-Object { "$_" }
    [pscustomobject]@{ Project = $project; Build = $build; Log = $log }
}

$assembliesToCompile = (Get-Content "$repo/src/MultipleInheritance.Rider/Rider/org/janepa/multipleinheritance/AssembliesToCompile.txt") -join ';'
$jobs = foreach ($project in $Projects) {
    Start-Job $check -ArgumentList $project, $PSScriptRoot, $work, $engine.FullName, $feed.FullName, $version, $WithoutPlugin.IsPresent, $assembliesToCompile
}
$results = $jobs | Wait-Job | Receive-Job
$jobs | Remove-Job

# The warnings that the package's suppressor, its compiler extension and the plugin are about. Other warnings are a matter of style.
$relevant = '^(CS0109|CS0184|CS8509|CS8794|MI\d+|SuspiciousTypeConversion\.Global|MemberHidesInterfaceMemberWithDefaultImplementation)$'
$failures = 0
foreach ($result in $results) {
    $project = $result.Project
    $root = "$PSScriptRoot/$project"
    $expected = @(Get-ChildItem $root -Filter *.cs | ForEach-Object {
        $file = $_
        Select-String -Path $file.FullName -Pattern '//! (\w+)( \((compiler|Rider) only)?' | ForEach-Object {
            [pscustomobject]@{ Key = "$($file.Name):$($_.LineNumber) $($_.Matches[0].Groups[1].Value)"; Only = $_.Matches[0].Groups[3].Value }
        }
    })

    $compiler = @(foreach ($line in $result.Build) {
        if ($line -match '([^\\/]+\.cs)\((\d+),\d+\): (error|warning) (\w+):') {
            $file, $number, $severity, $id = $Matches[1..4]
            if ($severity -eq 'error') { "${file}:$number error" } elseif ($id -match $relevant) { "${file}:$number $id" }
        }
    }) | Sort-Object -Unique

    $report = "$work/$project.xml"
    if (-not (Test-Path $report)) { $result.Log | Out-Host; throw "InspectCode wrote no report for $project." }
    [xml] $xml = Get-Content $report -Raw
    $severities = @{}
    foreach ($type in $xml.Report.IssueTypes.IssueType) { $severities[$type.Id] = $type.Severity }
    $messages = @{}
    $rider = @(foreach ($issue in $xml.SelectNodes('//Issue')) {
        $id = $issue.TypeId -replace '^CSharpWarnings::', ''
        $kind = if ($severities[$issue.TypeId] -eq 'ERROR') { 'error' } elseif ($id -match $relevant) { $id } else { continue }
        $line = if ($issue.Line) { $issue.Line } else { 1 }
        $key = "$(Split-Path $issue.File -Leaf):$line $kind"
        $messages[$key] = @($messages[$key]) + $issue.Message
        $key
    }) | Sort-Object -Unique

    foreach ($side in @(@{ Name = 'compiler'; Found = $compiler }, @{ Name = 'Rider'; Found = $rider })) {
        $marks = @($expected | Where-Object { $_.Only -in '', $side.Name } | ForEach-Object { $_.Key })
        $wrong = @($side.Found | Where-Object { $_ -and $_ -notin $marks })
        $missing = @($marks | Where-Object { $_ -notin $side.Found })
        $failures += $wrong.Count + $missing.Count
        '{0,-10} {1,-9} {2} expected, {3} unexpected, {4} missing' -f $project, $side.Name, $marks.Count, $wrong.Count, $missing.Count
        foreach ($key in $wrong) { "    unexpected  $key  $(if ($side.Name -eq 'Rider') { ($messages[$key] | Where-Object { $_ }) -join ' | ' })" }
        foreach ($key in $missing) { "    missing     $key" }
    }
    $result.Log | Select-String 'not active|MultipleInheritance\.Rider\.[A-Z]' | Select-Object -First 5 | ForEach-Object { "    log: $_" }
}

if ($failures) { throw "$failures differences." }
'All as expected.'
