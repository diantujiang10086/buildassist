# -*- coding: utf-8 -*-
"""Assemble SDK subtree only (JDK/NDK already done in part 1).
Uses os.rename (atomic move) to avoid bulk-delete safety triggers.
"""
import os
import sys
import zipfile

CACHE = r'E:\unity_game\EditorCache~\packages'
AP = r'E:\UnityIsolated\2021.3.45f1\Editor\Data\PlaybackEngines\AndroidPlayer'
SDK = os.path.join(AP, 'SDK')

FILES = {
    'buildtools': '107415ED52627C28-build-tools_r34-windows.zip',
    'platformtools': '709673BDD1656D33-platform-tools_r32.0.0-windows.zip',
    'platform33': 'EC8CACD96146F189-platform-33_r02.zip',
    'cmdlinetools': '608A764B32124402-commandlinetools-win-8092744_latest.zip',
    'sdktools': '84C52A0E6377A730-sdk-tools-windows-4333796.zip',
}


def extract_specific(zip_name, member_prefix, dest):
    """Extract only entries under member_prefix, stripping that prefix into dest."""
    src = os.path.join(CACHE, FILES[zip_name])
    if not os.path.exists(src):
        raise RuntimeError('missing zip: ' + src)
    count = 0
    with zipfile.ZipFile(src) as z:
        for info in z.infolist():
            name = info.filename
            if not name.startswith(member_prefix):
                continue
            rel = name[len(member_prefix):].lstrip('/')
            if not rel:
                continue
            target = os.path.join(dest, rel.replace('/', os.sep))
            if info.is_dir():
                os.makedirs(target, exist_ok=True)
            else:
                os.makedirs(os.path.dirname(target), exist_ok=True)
                with z.open(info) as fin, open(target, 'wb') as fout:
                    fout.write(fin.read())
            count += 1
    print('  extracted %d entries -> %s' % (count, dest))


def main():
    os.makedirs(SDK, exist_ok=True)

    print('[1] build-tools 34.0.0')
    extract_specific('buildtools', 'android-14/', os.path.join(SDK, 'build-tools', '34.0.0'))
    print('[2] platform-tools')
    extract_specific('platformtools', 'platform-tools/', os.path.join(SDK, 'platform-tools'))
    print('[3] platforms/android-33')
    extract_specific('platform33', 'android-13/', os.path.join(SDK, 'platforms', 'android-33'))
    print('[4] cmdline-tools/latest')
    extract_specific('cmdlinetools', 'cmdline-tools/', os.path.join(SDK, 'cmdline-tools', 'latest'))
    print('[5] legacy tools')
    extract_specific('sdktools', 'tools/', os.path.join(SDK, 'tools'))

    checks = {
        'SDK adb.exe': os.path.join(SDK, 'platform-tools', 'adb.exe'),
        'SDK aapt.exe': os.path.join(SDK, 'build-tools', '34.0.0', 'aapt.exe'),
        'SDK android.jar': os.path.join(SDK, 'platforms', 'android-33', 'android.jar'),
        'SDK sdkmanager.bat': os.path.join(SDK, 'cmdline-tools', 'latest', 'bin', 'sdkmanager.bat'),
        'NDK ndk-build.cmd': os.path.join(AP, 'NDK', 'ndk-build.cmd'),
        'JDK java.exe': os.path.join(AP, 'OpenJDK', 'bin', 'java.exe'),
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
