#!/bin/bash
# 純 Android SDK 手工建置腳本（不依賴 Gradle）
set -e

PROJ="$(cd "$(dirname "$0")" && pwd)"
JDK=/home/user/build/jdk17
SDK=/home/user/build/android-sdk
BT=$SDK/build-tools/36.0.0
ANDROID_JAR=$SDK/platforms/android-35/android.jar

OUT=$PROJ/build
rm -rf "$OUT"/gen "$OUT"/obj "$OUT"/dex "$OUT"/res "$OUT"/*.apk "$OUT"/srcs.txt "$OUT"/classes.txt
mkdir -p "$OUT/gen" "$OUT/obj" "$OUT/dex" "$OUT/res"

echo "==> 1/6 aapt2 compile"
"$BT/aapt2" compile --dir "$PROJ/res" -o "$OUT/res/res.zip"

echo "==> 2/6 aapt2 link"
"$BT/aapt2" link \
  -o "$OUT/base.apk" \
  -I "$ANDROID_JAR" \
  --manifest "$PROJ/AndroidManifest.xml" \
  -R "$OUT/res/res.zip" \
  --java "$OUT/gen" \
  --min-sdk-version 24 \
  --target-sdk-version 35 \
  --auto-add-overlay

echo "==> 3/6 javac"
find "$PROJ/src" "$OUT/gen" -name '*.java' > "$OUT/srcs.txt"
"$JDK/bin/javac" -source 1.8 -target 1.8 \
  -bootclasspath "$ANDROID_JAR" \
  -classpath "$ANDROID_JAR" \
  -encoding UTF-8 -nowarn \
  -d "$OUT/obj" \
  @"$OUT/srcs.txt"

echo "==> 4/6 d8"
find "$OUT/obj" -name '*.class' > "$OUT/classes.txt"
"$BT/d8" --lib "$ANDROID_JAR" --min-api 24 --release \
  --output "$OUT/dex" \
  @"$OUT/classes.txt"

echo "==> 5/6 打包 classes.dex"
cp "$OUT/base.apk" "$OUT/unsigned.apk"
cd "$OUT/dex" && zip -q -X "$OUT/unsigned.apk" classes.dex && cd "$PROJ"

echo "==> 6/6 zipalign + 簽名"
"$BT/zipalign" -f 4 "$OUT/unsigned.apk" "$OUT/aligned.apk"

KS="$PROJ/build/debug.keystore"
if [ ! -f "$KS" ]; then
  "$JDK/bin/keytool" -genkeypair -v -keystore "$KS" -storepass android \
    -alias androiddebugkey -keypass android -keyalg RSA -keysize 2048 \
    -validity 10950 -dname "CN=gifdup, OU=dev, O=yunghsin, L=Taipei, C=TW" >/dev/null 2>&1
fi
"$BT/apksigner" sign --ks "$KS" --ks-pass pass:android \
  --key-pass pass:android --min-sdk-version 24 \
  --out "$PROJ/gif-dup-finder-android-v1.0.0.apk" "$OUT/aligned.apk"

"$BT/apksigner" verify --print-certs "$PROJ/gif-dup-finder-android-v1.0.0.apk" | head -5
ls -l "$PROJ/gif-dup-finder-android-v1.0.0.apk"
