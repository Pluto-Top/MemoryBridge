$ErrorActionPreference='Stop'
$dotnet=Join-Path $HOME '.dotnet10\dotnet.exe'
if(!(Test-Path -LiteralPath $dotnet)){$dotnet=(Get-Command dotnet -ErrorAction Stop).Source}
$dir=Join-Path ([IO.Path]::GetTempPath()) ('mb-ui-'+[guid]::NewGuid().ToString('N'))
$bin=Join-Path $dir 'build'
$oldData=$env:LOCALAPPDATA
$oldCheck=$env:MB_CHECK
try{
    & $dotnet publish "$PSScriptRoot\desktop\MemoryBridge.csproj" -m:1 -c Release --no-self-contained -o $bin -p:VerifyUI=true -v:q
    if($LASTEXITCODE -ne 0){throw 'Test build failed'}
    Copy-Item -LiteralPath "$PSScriptRoot\runtime" -Destination "$bin\runtime" -Recurse
    Copy-Item -LiteralPath "$PSScriptRoot\sync" -Destination "$bin\sync" -Recurse
    $python=Join-Path $HOME 'AppData\Local\Programs\Python\Python312\python.exe'
if(!(Test-Path -LiteralPath $python)){$python=(Get-Command python -ErrorAction Stop).Source}
    & $python -I -B -X utf8 -c "import sys,os;sys.path.insert(0,sys.argv[1]);os.environ['SR_CHECK_ID']='a041ccdee4c2aaaa';import bridge as b;db=b.database();connection=db.__enter__();b.setkey(connection,'installed',1);b.stats(connection,'dsh',1,False);b.stats(connection,'codex/room',0,True);b.log_decision(connection,'codex',False,'skipped','','暂存一条待补记示例句','未达到重要度阈值（可按需补记）',30,None,True);b.log_decision(connection,'dsh',False,'skipped','','（含隐私、敏感或禁止共享内容，未留存原文）','触发隐私或安全规则拦截',0,None,False);db.__exit__(None,None,None)" "$bin\sync"
    if($LASTEXITCODE -ne 0){throw 'Shared test fixture failed'}
    $env:MB_CHECK=$dir
    $env:LOCALAPPDATA=Join-Path $dir 'data'
    [IO.Directory]::CreateDirectory($env:LOCALAPPDATA) | Out-Null
    $app=(Get-ChildItem -LiteralPath $bin -File -Filter '*.exe').FullName
    $proc=Start-Process -FilePath $app -WorkingDirectory $bin -WindowStyle Hidden -PassThru
    if(!$proc.WaitForExit(90000)){throw 'Test run timed out'}
    $log=Get-Content -LiteralPath "$dir\checks.txt" -Encoding utf8
    $log
    if($proc.ExitCode -ne 0 -or $log[-1] -ne 'DONE'){throw 'UI test run failed'}
    Write-Output ("UI checks passed: " + ($log | Where-Object {$_ -like 'PASS *'}).Count)
    Write-Output "Temporary results: $dir"
}finally{
    $env:LOCALAPPDATA=$oldData
    $env:MB_CHECK=$oldCheck
}
