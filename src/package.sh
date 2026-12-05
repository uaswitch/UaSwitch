#!/bin/bash
# Пакує реліз: ../out/UaSwitch-win.zip = UaSwitch.exe + README.txt + LICENSE.txt + THIRD-PARTY-NOTICES.txt
# Запуск після build.sh:  bash package.sh
set -e
cd "$(dirname "$0")"
VER=$(grep -oP 'AssemblyInformationalVersion\("\K[^"]+' AssemblyInfo.cs || grep -oP 'AssemblyVersion\("\K[0-9]+\.[0-9]+\.[0-9]+' AssemblyInfo.cs)
# Вміст архіву лишаємо й у ../out/package — GitHub Actions викладає його як артефакт (для підпису SignPath)
TMP=../out/package
rm -rf "$TMP" && mkdir -p "$TMP"
cp ../out/UaSwitch.exe "$TMP/"
sed "s/{VER}/$VER/" dist/README.txt > "$TMP/README.txt"
cp dist/THIRD-PARTY-NOTICES.txt "$TMP/"
# LICENSE з CRLF, щоб читався в будь-якому Блокноті
sed 's/$/\r/' ../LICENSE > "$TMP/LICENSE.txt"
rm -f ../out/UaSwitch-win.zip
(cd "$TMP" && zip -q -X ../UaSwitch-win.zip UaSwitch.exe README.txt LICENSE.txt THIRD-PARTY-NOTICES.txt)
echo "OK: ../out/UaSwitch-win.zip ($VER)"
