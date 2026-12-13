"""Exercise packaged file registration in an isolated HKCU test key on Windows."""
from pathlib import Path
import runpy
import sys
import uuid
import winreg
from unittest.mock import patch


def remove_tree(parent, name):
    with winreg.OpenKey(parent, name) as key:
        while winreg.QueryInfoKey(key)[0]:
            remove_tree(key, winreg.EnumKey(key, 0))
    winreg.DeleteKey(parent, name)


def verify(build):
    executable = (build / 'GSS.exe').resolve(strict=True)
    helper = runpy.run_path(str(build / 'apps/desktop/electron/register-project.py'))
    registry = winreg.HKEY_CURRENT_USER
    test_key = 'Software\\GSS-Association-Test-' + uuid.uuid4().hex
    try:
        with winreg.CreateKey(registry, test_key) as user, winreg.CreateKey(user, r'Software\Classes') as classes:
            with patch.object(winreg, 'HKEY_CURRENT_USER', user), patch.object(winreg, 'HKEY_CLASSES_ROOT', classes), \
                    patch('ctypes.windll.shell32.SHChangeNotify') as notify:
                helper['register'](executable)
                prog = winreg.QueryValue(classes, '.gssproj')
                assert prog == helper['PROG_ID']
                cmd = winreg.QueryValue(classes, prog + r'\shell\open\command')
                assert cmd == f'"{executable}" --project "%1"'
                with winreg.OpenKey(user, r'Software\RegisteredApplications') as apps:
                    capabilities, _ = winreg.QueryValueEx(apps, helper['APP_NAME'])
                with winreg.OpenKey(user, capabilities + r'\FileAssociations') as types:
                    assert winreg.QueryValueEx(types, '.gssproj')[0] == prog
                winreg.SetValue(classes, '.gssproj', winreg.REG_SZ, 'Other.Project')
                helper['register'](executable)
                assert winreg.QueryValue(classes, '.gssproj') == 'Other.Project'
                with winreg.OpenKey(classes, r'.gssproj\OpenWithProgids') as choices:
                    assert winreg.QueryValueEx(choices, prog)[0] == ''
                assert notify.call_count == 2
    finally:
        remove_tree(registry, test_key)
    print('Per-user registration, quoted command, repeat registration and existing association passed.')


if __name__ == '__main__':
    verify(Path(sys.argv[1]))
