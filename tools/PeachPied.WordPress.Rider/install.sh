#!/usr/bin/env bash
set -euo pipefail
cd -P "$(dirname "$0")"
name=PeachPied.WordPress.Rider
app="${RIDER_APP:-$HOME/Applications/Rider.app}"
profile="${RIDER_CONFIG:-$HOME/Library/Application Support/JetBrains/Rider2026.3}"
backend="$app/Contents/lib/ReSharperHost"
if [[ ! -f "$backend/JetBrains.ReSharper.Psi.dll" || ! -d "$profile" ]]; then
    echo "Set RIDER_APP and RIDER_CONFIG to the Rider 2026.3 app and profile paths." >&2
    exit 1
fi

dotnet build "$name.csproj" -c Release "-p:RiderBackend=$backend"
out="$PWD/bin/Release/net10.0"
mkdir -p obj/plugin/META-INF
cp plugin.xml obj/plugin/META-INF/
jdk="$app/Contents/jbr/Contents/Home/bin"
"$jdk/javac" -proc:none -classpath "$app/Contents/lib/*" -d obj/plugin ./*.java
(cd obj/plugin && zip -qr - META-INF/plugin.xml net > "$out/$name.jar")
dest="$profile/plugins/$name"
mkdir -p "$dest/lib" "$dest/dotnet"
cp "$out/$name.jar" "$dest/lib/"
cp "$out/$name.dll" "$out/$name.pdb" "$out/Devsense.PHP.Parser.dll" "$dest/dotnet/"
echo "Installed in $dest. Restart Rider to load the navigation provider."
