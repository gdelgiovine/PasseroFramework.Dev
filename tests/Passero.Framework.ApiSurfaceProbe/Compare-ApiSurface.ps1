param([string]$OutputRoot = 'Passero.Framework/bin/Release')

$ErrorActionPreference = 'Stop'

# No NuGet dependency and no Assembly.Load: inspect public metadata without
# trying to resolve different CLR/EF/Wisej dependencies in this host process.
Add-Type -AssemblyName System.Reflection.Metadata

function Get-PublicApiSurface([string]$assemblyPath) {
  $result = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
  $stream = [System.IO.File]::OpenRead((Resolve-Path $assemblyPath).Path)
  $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
  try {
    $md = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    foreach ($handle in $md.TypeDefinitions) {
      $type = $md.GetTypeDefinition($handle)
      $visibility = $type.Attributes -band [System.Reflection.TypeAttributes]::VisibilityMask
      if ($visibility -ne [System.Reflection.TypeAttributes]::Public) { continue }

      $ns = $md.GetString($type.Namespace)
      if (-not $ns.StartsWith('Passero.Framework', [StringComparison]::Ordinal)) { continue }
      $fullName = "$ns.$($md.GetString($type.Name))"
      [void]$result.Add("T:$fullName")

      foreach ($methodHandle in $type.GetMethods()) {
        $method = $md.GetMethodDefinition($methodHandle)
        $access = $method.Attributes -band [System.Reflection.MethodAttributes]::MemberAccessMask
        if ($access -ne [System.Reflection.MethodAttributes]::Public) { continue }
        $methodName = $md.GetString($method.Name)
        $parameterCount = 0
        foreach ($parameterHandle in $method.GetParameters()) {
          $parameter = $md.GetParameter($parameterHandle)
          if ($parameter.SequenceNumber -gt 0) { $parameterCount++ }
        }
        [void]$result.Add("M:$fullName::$methodName/$parameterCount")
      }
    }
  }
  finally {
    $pe.Dispose()
    $stream.Dispose()
  }
  return $result
}

$frameworks = @('net48', 'net481', 'net8.0', 'net9.0', 'net10.0')
$api = @{}
foreach ($tfm in $frameworks) {
  $assemblyPath = Join-Path $OutputRoot "$tfm/Passero.Framework.dll"
  if (-not (Test-Path -LiteralPath $assemblyPath -PathType Leaf)) {
    throw "Assembly missing: $assemblyPath"
  }
  $api[$tfm] = Get-PublicApiSurface $assemblyPath
  foreach ($requiredType in @(
    'T:Passero.Framework.ViewModel`1',
    'T:Passero.Framework.Repository`1',
    'T:Passero.Framework.ExecutionResult'
  )) {
    if (-not $api[$tfm].Contains($requiredType)) {
      throw "Missing required API $requiredType on $tfm"
    }
  }
  $typeCount = @($api[$tfm] | Where-Object { $_.StartsWith('T:') }).Count
  Write-Host "PASS: $tfm metadata readable; public Passero types=$typeCount, API members=$($api[$tfm].Count)"
}

$baseline = $api['net8.0']
foreach ($tfm in @('net9.0', 'net10.0', 'net48', 'net481')) {
  $missing = @($baseline | Where-Object { -not $api[$tfm].Contains($_) } | Sort-Object)
  $additional = @($api[$tfm] | Where-Object { -not $baseline.Contains($_) } | Sort-Object)
  Write-Host "===== Public API delta $tfm vs net8.0 ====="
  Write-Host "Missing from target=$($missing.Count); target-only=$($additional.Count)"
  foreach ($entry in $missing | Select-Object -First 35) { Write-Host "MISSING: $entry" }
  foreach ($entry in $additional | Select-Object -First 35) { Write-Host "TARGET-ONLY: $entry" }
  if ($missing.Count -gt 35 -or $additional.Count -gt 35) {
    Write-Host '... (additional entries omitted)'
  }
}

Write-Host 'PASS: public API metadata inventory completed (differences need semantic review)'
