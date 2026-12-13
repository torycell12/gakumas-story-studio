"""Register the portable GSS executable as a per-user Windows project handler."""
import ctypes
from pathlib import Path
import sys
import winreg

PROG_ID = 'GakumasStoryStudio.Project'
APP_NAME = 'Gakumas Story Studio'
CAPABILITIES = r'Software\GakumasStoryStudio\Capabilities'
CLASSES = r'Software\Classes'


def register(executable):
    executable = executable.resolve(strict=True)
    if executable.name.lower() != 'gss.exe' or not executable.is_file():
        raise ValueError('请从便携版 GSS.exe 注册工程文件')

    def write(key, name, value):
        with winreg.CreateKeyEx(winreg.HKEY_CURRENT_USER, key, 0, winreg.KEY_SET_VALUE) as handle:
            winreg.SetValueEx(handle, name, 0, winreg.REG_SZ, value)

    prog = CLASSES + '\\' + PROG_ID
    command = f'"{executable}" --project "%1"'
    write(prog, '', 'GSS 演出工程')
    write(prog + r'\DefaultIcon', '', f'"{executable}",0')
    write(prog + r'\shell\open\command', '', command)
    write(prog + r'\Application', 'ApplicationName', APP_NAME)
    app = CLASSES + r'\Applications\GSS.exe'
    write(app, 'FriendlyAppName', APP_NAME)
    write(app + r'\SupportedTypes', '.gssproj', '')
    write(app + r'\shell\open\command', '', command)
    write(CAPABILITIES, 'ApplicationName', APP_NAME)
    write(CAPABILITIES, 'ApplicationDescription', '打开和编辑 GSS 演出工程')
    write(CAPABILITIES + r'\FileAssociations', '.gssproj', PROG_ID)
    write(r'Software\RegisteredApplications', APP_NAME, CAPABILITIES)
    extension = CLASSES + r'\.gssproj'
    write(extension + r'\OpenWithProgids', PROG_ID, '')
    try:
        existing = winreg.QueryValue(winreg.HKEY_CLASSES_ROOT, '.gssproj')
    except FileNotFoundError:
        existing = None
    if not existing:
        write(extension, '', PROG_ID)
    ctypes.windll.shell32.SHChangeNotify(0x08000000, 0, None, None)  # SHCNE_ASSOCCHANGED


if __name__ == '__main__':
    try:
        register(Path(sys.argv[1]))
    except (OSError, ValueError) as error:
        sys.exit(str(error))
