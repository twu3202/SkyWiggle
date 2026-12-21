#!/usr/bin/env bash
# Build and re-extract the Apple silicon app. Never launch it or request TCC access.
set -euo pipefail
cd "$(dirname "$0")"
source native.sh
mkdir -p dist
work=$(mktemp -d "$PWD/build/app.XXXXXXXX")
stem=SkyWiggle-macOS-arm64
app="$work/stage/SkyWiggle Desktop.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
swiftbuild -warnings-as-errors src/*.swift -o "$app/Contents/MacOS/SkyWiggleDesktop"
cp Info.plist "$app/Contents/"
cp LICENSE NOTICE ReadMe*.txt resources/{Worm.png,SkyWiggle.icns,NegModel.json,Qwen4.LICENSE} "$app/Contents/Resources/"
cp -R resources/{en,zh-Hans}.lproj "$app/Contents/Resources/"
cp ReadMe*.txt "$work/stage/"
plutil -lint "$app/Contents/Info.plist" Desktop.entitlements
codesign --force --sign - --options runtime --entitlements Desktop.entitlements "$app"
codesign --verify --deep --strict --verbose=2 "$app"
ditto -c -k --norsrc --noextattr "$work/stage" "$work/$stem.zip"
ditto -x -k "$work/$stem.zip" "$work/check"
checked="$work/check/SkyWiggle Desktop.app"
codesign --verify --deep --strict --verbose=2 "$checked"
codesign -d --entitlements - --xml "$checked" > "$work/signed.plist"
otool -L "$checked/Contents/MacOS/SkyWiggleDesktop" > "$work/deps"
python3 -ISB - "$work" "$stem" <<'PY'
import hashlib, pathlib, plistlib, sys, zipfile
work = pathlib.Path(sys.argv[1])
base = "SkyWiggle Desktop.app/Contents/"
exe = base+"MacOS/SkyWiggleDesktop"
expected = {"ReadMe.txt","ReadMe.zh-Hans.txt",base+"Info.plist",exe,base+"_CodeSignature/CodeResources"}
expected |= {base+"Resources/"+r for r in ["Worm.png","SkyWiggle.icns","LICENSE","NOTICE","ReadMe.txt","ReadMe.zh-Hans.txt","NegModel.json","en.lproj/InfoPlist.strings","zh-Hans.lproj/InfoPlist.strings","Qwen4.LICENSE"]}
with zipfile.ZipFile(work/(sys.argv[2]+".zip")) as z:
    files = [p for p in z.namelist() if not p.endswith("/")]
    assert len(files)==len(expected) and set(files)==expected, files
    for name in files:
        assert z.read(name)==(work/"stage"/name).read_bytes()==(work/"check"/name).read_bytes()
    assert hashlib.sha256(z.read(base+"Resources/NegModel.json")).hexdigest()=="4e07e4f944c008f53c4c620868b02abe408a6e8b97e2727b9c231d4f975a7948"
    assert hashlib.sha256(z.read(base+"Resources/Qwen4.LICENSE")).hexdigest()=="bbedc3fda3305820b977265f01b8619d87570a6739de3a5582c3464840f1e57a"
    assert b"/Users/" not in z.read(exe)
    info=plistlib.loads(z.read(base+"Info.plist"))
    assert info["NSMicrophoneUsageDescription"] and info["LSMinimumSystemVersion"]=="14.0"
    assert plistlib.loads((work/"signed.plist").read_bytes())=={"com.apple.security.device.audio-input":True}
    assert all(k.lstrip().startswith(("/System/","/usr/lib/","@rpath/libswift")) for k in (work/"deps").read_text().splitlines()[1:]), "non-system dependency"
    print("Archive PASS",len(files),"files, byte-identical after extraction")
PY
shasum -a 256 src/* build.sh native.sh LICENSE NOTICE ReadMe*.txt resources/*.{png,icns,json,LICENSE} resources/*.lproj/InfoPlist.strings Info.plist Desktop.entitlements build/model.o build/weights.h > "$work/sources.sha256"
cp "$work/$stem.zip" dist/
printf '%s\n' "$work" > build/last-app
(cd dist && shasum -a 256 "$stem.zip" | tee SHA256SUMS)
