# -*- coding: utf-8 -*-
"""Assemble isolated Android SDK/NDK/JDK from downloaded component ZIPs.
Auxiliary for tool development validation; lays out the structure that
AndroidX64Probe.cs UseBundledTools() expects under AndroidPlayer/.
"""
import os
import sys
import zipfile
import shutil

CACHE = r'E:\unity_game\EditorCache~\packages'
AP = r'E:\UnityIsolated\2021.3.45f1\Editor\Data\PlaybackEngines\AndroidPlayer'

FILES = {
    'jdk': '45C65861D95D6D46-jdk11.0.14.1-1_85218201fea144521d643808d167605d6d46cd4fe44ee4001991a3a4b76fdd64.zip',
    'ndk': 'C70EF7CF146514D9-android-ndk-r21d-windows-x86_64.zip',
    'sdktools': '84C52A0E6377A730-sdk-tools-windows-4333796.zip',
    'buildtools': '107415ED52627C28-build-tools_r34-windows.zip',
    'platformtools': '709673BDD1656D33-platform-tools_r32.0.0-windows.zip',
    'platform33': 'EC8CACD96146F189-platform-33_r02.zip',
    'cmdlinetools': '608A764B32124402-commandlinetools-win-8092744_latest.zip',
}


def extract(zip_name, dest):
    src = os.path.join(CACHE, FILES[zip_name])
    if not os.path.exists(src):
        raise RuntimeError('missing zip: ' + src)
    print('extract %s -> %s' % (FILES[zip_name][:16], dest))
    with zipfile.ZipFile(src) as z:
        z.extractall(dest)


def move_tree(src, dst):
    if os.path.exists(dst):
        shutil.rmtree(dst)
    if not os.path.exists(src):
        raise RuntimeError('source missing: ' + src)
    # dst parent
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    shutil.move(src, dst)
    print('  moved -> %s' % dst)


def main():
    sdk = os.path.join(AP, 'SDK')
    ndk = os.path.join(AP, 'NDK')
    jdk = os.path.join(AP, 'OpenJDK')
    os.makedirs(sdk, exist_ok=True)

    # 1. JDK: zip top-level contains bin/lib/conf directly -> extract into OpenJDK
    print('[1] OpenJDK')
    os.makedirs(jdk, exist_ok=True)
    extract('jdk', jdk)

    # 2. NDK: top-level android-ndk-r21d -> extract to temp then move contents to NDK
    print('[2] NDK')
    tmp = os.path.join(AP, '_tmp_ndk')
    if os.path.exists(tmp):
        shutil.rmtree(tmp)
    extract('ndk', tmp)
    ndk_src = os.path.join(tmp, 'android-ndk-r21d')
    if os.path.exists(ndk):
        shutil.rmtree(ndk)
    shutil.move(ndk_src, ndk)
    shutil.rmtree(tmp, ignore_errors=True)
    print('  NDK -> %s' % ndk)

    # 3. SDK build-tools: zip top android-14 -> SDK/build-tools/34.0.0
    print('[3] SDK build-tools 34.0.0')
    tmp = os.path.join(AP, '_tmp_bt')
    if os.path.exists(tmp):
        shutil.rmtree(tmp)
    extract('buildtools', tmp)
    bt = os.path.join(sdk, 'build-tools')
    os.makedirs(bt, exist_ok=True)
    move_tree(os.path.join(tmp, 'android-14'), os.path.join(bt, '34.0.0'))
    shutil.rmtree(tmp, ignore_errors=True)

    # 4. platform-tools
    print('[4] SDK platform-tools')
    tmp = os.path.join(AP, '_tmp_pt')
    if os.path.exists(tmp):
        shutil.rmtree(tmp)
    extract('platformtools', tmp)
    move_tree(os.path.join(tmp, 'platform-tools'), os.path.join(sdk, 'platform-tools'))
    shutil.rmtree(tmp, ignore_errors=True)

    # 5. platforms/android-33 (top android-13)
    print('[5] SDK platforms/android-33')
    tmp = os.path.join(AP, '_tmp_pl33')
    if os.path.exists(tmp):
        shutil.rmtree(tmp)
    extract('platform33', tmp)
    plats = os.path.join(sdk, 'platforms')
    os.makedirs(plats, exist_ok=True)
    move_tree(os.path.join(tmp, 'android-13'), os.path.join(plats, 'android-33'))
    shutil.rmtree(tmp, ignore_errors=True)

    # 6. cmdline-tools -> SDK/cmdline-tools/latest (zip top cmdline-tools/bin...)
    print('[6] SDK cmdline-tools/latest')
    tmp = os.path.join(AP, '_tmp_clt')
    if os.path.exists(tmp):
        shutil.rmtree(tmp)
    extract('cmdlinetools', tmp)
    clt = os.path.join(sdk, 'cmdline-tools')
    os.makedirs(clt, exist_ok=True)
    move_tree(os.path.join(tmp, 'cmdline-tools'), os.path.join(clt, 'latest'))
    shutil.rmtree(tmp, ignore_errors=True)

    # 7. legacy sdk tools (top tools) -> SDK/tools
    print('[7] SDK tools (legacy)')
    tmp = os.path.join(AP, '_tmp_st')
    if os.path.exists(tmp):
        shutil.rmtree(tmp)
    extract('sdktools', tmp)
    move_tree(os.path.join(tmp, 'tools'), os.path.join(sdk, 'tools'))
    shutil.rmtree(tmp, ignore_errors=True)

    # verify
    checks = {
        'JDK java.exe': os.path.join(jdk, 'bin', 'java.exe'),
        'NDK ndk-build.cmd': os.path.join(ndk, 'ndk-build.cmd'),
        'SDK adb.exe': os.path.join(sdk, 'platform-tools', 'adb.exe'),
        'SDK aapt.exe': os.path.join(sdk, 'build-tools', '34.0.0', 'aapt.exe'),
        'SDK android.jar': os.path.join(sdk, 'platforms', 'android-33', 'android.jar'),
        'SDK sdkmanager.bat': os.path.join(sdk, 'cmdline-tools', 'latest', 'bin', 'sdkmanager.bat'),
    }
    print('\n=== VERIFY ===')
    all_ok = True
    for name, path in checks.items():
        ok = os.path.exists(path)
        all_ok &= ok
        print('  %-24s %s' % (name, 'OK' if ok else 'MISSING'))
    print('\nASSEMBLE_RESULT %s' % ('OK' if all_ok else 'INCOMPLETE'))
    return 0 if all_ok else 1


if __name__ == '__main__':
    sys.exit(main())
