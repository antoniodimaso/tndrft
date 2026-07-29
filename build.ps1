$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

dotnet --info
dotnet restore MERD.sln
dotnet build MERD.sln -c Release --no-restore
dotnet test MERD.sln -c Release --no-build
