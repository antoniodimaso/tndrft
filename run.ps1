$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

dotnet restore .\MERD.sln
dotnet run --project .\src\MERD.Wpf\MERD.Wpf.csproj
