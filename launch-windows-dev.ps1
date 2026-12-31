& (Join-Path $PSScriptRoot ("scripts\" + [System.IO.Path]::GetFileName($MyInvocation.MyCommand.Path))) @args
exit $LASTEXITCODE
