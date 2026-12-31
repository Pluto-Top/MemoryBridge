$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
$local=Join-Path $HOME '.dotnet10\dotnet.exe'
if(Test-Path -LiteralPath $local){
    $dotnet=$local
    $env:DOTNET_ROOT=Split-Path -Parent $local
}else{$dotnet=(Get-Command dotnet -ErrorAction Stop).Source}
$engine=Join-Path $PSScriptRoot 'runtime'
$ui=Join-Path $PSScriptRoot 'desktop\bin\publish'
& $dotnet publish "$PSScriptRoot\cabinet\engine\Cabinet.csproj" -m:1 -c Release --no-self-contained -o $engine -v:q -p:DebugType=None
if($LASTEXITCODE -ne 0){throw 'Cabinet build failed'}
& $dotnet publish "$PSScriptRoot\desktop\MemoryBridge.csproj" -m:1 -c Release --no-self-contained -o $ui -v:q -p:VerifyUI=false
if($LASTEXITCODE -ne 0){throw 'Desktop build failed'}
Get-ChildItem -LiteralPath $ui -File | Copy-Item -Destination $PSScriptRoot -Force
Write-Output 'MemoryBridge 0.5.21 desktop build complete.'
