#!/bin/bash
# Builds TinyCodeLab.exe (a single file, .NET Framework 4.8 which is part of Windows 10/11) and zips it.
# Works on a Mac or Linux with the .NET SDK installed; no Windows needed to build.
set -e
cd "$(dirname "$0")/App"
VERSION=$(grep -o '<Version>[^<]*' TinyCodeLab.csproj | cut -d'>' -f2)
rm -rf ../dist && mkdir -p ../dist/TinyCodeLab
dotnet build -c Release -o ../dist/TinyCodeLab
rm -f ../dist/TinyCodeLab/*.pdb
(cd ../dist && zip -qr "TinyCodeLab-$VERSION-windows.zip" TinyCodeLab)
echo "Built: $(cd ../dist && pwd)/TinyCodeLab-$VERSION-windows.zip"
