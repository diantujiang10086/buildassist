# -*- coding: utf-8 -*-
"""Auxiliary-only GUI driver for Xunlei (Thunder) downloads.
Used strictly during tool development to validate download acceleration.
NOT part of the shipped tool. Uses pure-python win32gui + keyboard + mouse_event.
"""
import sys
import time
import win32gui
import win32con
import keyboard

THUNDER_EXE = r'C:\Program Files (x86)\Thunder Network\Thunder\Program\Thunder.exe'
DOWNLOAD_DIR = r'G:\迅雷下载'


def list_windows():
    found = []

    def cb(hwnd, _):
        if win32gui.IsWindowVisible(hwnd):
            title = win32gui.GetWindowText(hwnd)
            cls = win32gui.GetClassName(hwnd)
            if title:
                found.append((hwnd, title, cls))

    win32gui.EnumWindows(cb, None)
    return found


def find_window(keyword):
    for hwnd, title, cls in list_windows():
        if keyword in title:
            return hwnd, title, cls
    return None, None, None


def activate(hwnd):
    try:
        win32gui.ShowWindow(hwnd, 5)
        win32gui.SetForegroundWindow(hwnd)
        return True
    except Exception as e:
        print('activate failed: %s' % e)
        return False


def enum_children(hwnd):
    out = []

    def cb(child, _):
        cls = win32gui.GetClassName(child)
        text = win32gui.GetWindowText(child)
        rect = win32gui.GetWindowRect(child)
        out.append((child, cls, text, rect))

    try:
        win32gui.EnumChildWindows(hwnd, cb, None)
    except Exception as e:
        print('enum children failed: %s' % e)
    return out


def click(x, y):
    win32con.MOUSEEVENTF_LEFTDOWN if False else None  # noop ref
    import ctypes
    u = ctypes.windll.user32
    u.SetCursorPos(int(x), int(y))
    u.mouse_event(0x0002, 0, 0, 0, 0)  # LEFTDOWN
    u.mouse_event(0x0004, 0, 0, 0, 0)  # LEFTUP


def cmd_list():
    print('=== Visible windows ===')
    for hwnd, title, cls in list_windows():
        if any(k in title for k in ('迅雷', 'Thunder', '新建任务', '任务面板', '下载')):
            print('  hwnd=%s cls=%s title=%s' % (hwnd, cls, title))


def cmd_children(keyword='新建任务'):
    hwnd, title, cls = find_window(keyword)
    if not hwnd:
        print('NO_PANEL')
        return
    print('PANEL hwnd=%s title=%s' % (hwnd, title))
    for child, ccls, text, rect in enum_children(hwnd):
        print('  child=%s cls=%s text="%s" rect=%s' % (child, ccls, text, rect))


def cmd_confirm_text(text_keyword, panel_keyword='新建任务'):
    hwnd, title, cls = find_window(panel_keyword)
    if not hwnd:
        print('NO_PANEL')
        return
    for child, ccls, text, rect in enum_children(hwnd):
        if text_keyword in text:
            x = (rect[0] + rect[2]) // 2
            y = (rect[1] + rect[3]) // 2
            print('CLICK child=%s text="%s" at (%s,%s)' % (child, text, x, y))
            activate(hwnd)
            time.sleep(0.4)
            click(x, y)
            print('CLICKED')
            return
    print('NO_MATCHING_CONTROL  keyword=%s' % text_keyword)


if __name__ == '__main__':
    if len(sys.argv) < 2:
        print('usage: thunder_gui_helper.py list|children|confirm|clicktext [args]')
        sys.exit(0)
    action = sys.argv[1]
    if action == 'list':
        cmd_list()
    elif action == 'children':
        cmd_children(sys.argv[2] if len(sys.argv) > 2 else '新建任务')
    elif action == 'confirm':
        kw = sys.argv[2] if len(sys.argv) > 2 else '新建任务'
        hwnd, title, cls = find_window(kw)
        if not hwnd:
            print('NO_PANEL')
        elif activate(hwnd):
            time.sleep(0.6)
            keyboard.press_and_release('enter')
            print('SENT_ENTER hwnd=%s' % hwnd)
    elif action == 'clicktext':
        cmd_clicktext = sys.argv[2] if len(sys.argv) > 2 else '立即下载'
        cmd_confirm_text(cmd_clicktext)
    elif action == 'clickat':
        # clickat <x> <y> : absolute screen coords
        x = int(sys.argv[2]); y = int(sys.argv[3])
        click(x, y)
        print('CLICKED_AT %s,%s' % (x, y))
    elif action == 'shot':
        # shot <outpath> [hwnd]
        out = sys.argv[2]
        from PIL import ImageGrab
        hwnd = int(sys.argv[3]) if len(sys.argv) > 3 else None
        if hwnd is None:
            hwnd, title, cls = find_window('迅雷')
            if not hwnd:
                hwnd, title, cls = find_window('Thunder')
        if not hwnd:
            print('NO_WINDOW')
            sys.exit(1)
        rect = win32gui.GetWindowRect(hwnd)
        img = ImageGrab.grab(bbox=rect)
        img.save(out)
        print('SHOT hwnd=%s rect=%s -> %s' % (hwnd, rect, out))
    elif action == 'clickpanel':
        # clickpanel <keyword> <rel_x> <rel_y> : relative to panel window
        kw = sys.argv[2]
        rx = int(sys.argv[3]); ry = int(sys.argv[4])
        hwnd, title, cls = find_window(kw)
        if not hwnd:
            print('NO_PANEL'); sys.exit(0)
        activate(hwnd); time.sleep(0.4)
        l, t, r, b = win32gui.GetWindowRect(hwnd)
        click(l + rx, t + ry)
        print('CLICKED_PANEL %s,%s (abs %s,%s)' % (rx, ry, l+rx, t+ry))
    else:
        print('unknown action: %s' % action)
