"""Private mount, exact identity and hashes, one fixed-format request. Run via python3 -I -S."""
import hashlib
import json
import os
from pathlib import Path
import plistlib
import re
import subprocess
import sys
import tempfile
import uuid
from contextlib import contextmanager

REQUEST = {'mac': b'DB1:MAC\n', 'win': b'DB1:WIN\n'}
FILES = ('config.plist', 'Drivers/OpenCanopy.efi', 'DBMAP.BIN')
DISKUTIL = '/usr/sbin/diskutil'


def require(valid, why):
    if not valid:
        raise RuntimeError(why)


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def info(selector):
    return plistlib.loads(subprocess.check_output([DISKUTIL, 'info', '-plist', selector]))


def identify(profile):
    d = info(str(uuid.UUID(profile['DiskUUID'])).upper())
    for field in ('DiskUUID', 'VolumeUUID', 'PartitionMapPartitionOffset', 'Size', 'VolumeName'):
        require(d.get(field) == profile[field], 'EFI 分区不匹配 / ' + field)
    require(d['Content'] == 'EFI' and d['FilesystemType'] == 'msdos' and d['Internal'], '目标并非内置 FAT EFI')
    parent = info(d['ParentWholeDisk'])
    require(parent['MediaName'] == profile['MediaName'] and parent['Size'] == profile['DriveSize'], '硬盘型号或容量不匹配')
    require(re.fullmatch(r'disk[0-9]+s[0-9]+', d['DeviceIdentifier']), '磁盘编号无效')
    return d


@contextmanager
def mounted(profile, readonly=False):
    before = identify(profile)
    require(not before.get('MountPoint'), '请先推出已挂载的测试 EFI，再试一次。')
    dev = before['DeviceIdentifier']
    tmp = Path(tempfile.mkdtemp(prefix='dualboot-', dir='/private/var/tmp'))
    try:
        cmd = [DISKUTIL, 'mount'] + (['readOnly'] if readonly else [])
        subprocess.run(cmd + ['nobrowse', '-mountPoint', str(tmp), dev], check=True, stdout=subprocess.DEVNULL)
        try:
            def guard():
                d = identify(profile)
                require(d['DeviceIdentifier'] == dev and d.get('MountPoint') == str(tmp)
                        and os.path.ismount(tmp) and (tmp/'EFI/OC').stat().st_dev == tmp.stat().st_dev,
                        '挂载点发生变化，已停止操作。')
            guard()
            yield tmp/'EFI/OC', guard
        finally:
            if os.path.ismount(tmp):
                require(info(dev).get('MountPoint') == str(tmp), '挂载点改变，请检查磁盘。')
                subprocess.run([DISKUTIL, 'unmount', dev], check=True, stdout=subprocess.DEVNULL)
    finally:
        if tmp.exists() and not os.path.ismount(tmp):
            tmp.rmdir()


def verify(oc, profile):
    for name in FILES:
        require(not (oc/name).is_symlink() and digest(oc/name) == profile['hashes'][name],
                '引导文件与已验证版本不符 / ' + name)
    data = (oc/'DBMAP.BIN').read_bytes()
    require(len(data) == 40 and data.startswith(b'DBMAP01\n') and data[8:24] != data[24:]
            and bytes(16) not in (data[8:24], data[24:]), '系统映射无效。')


def pending(oc):
    f = oc/'DBNEXT.TXT'
    if not f.exists():
        return 'default'
    require(f.is_file() and not f.is_symlink() and f.stat().st_size == 8, '已有未知的启动标记，请手动检查。')
    data = f.read_bytes()
    for key, value in REQUEST.items():
        if data == value:
            return key
    raise RuntimeError('启动标记内容无法识别，请手动检查。')


def change(oc, guard, action):
    require(action in ('mac', 'win', 'clear'), '无效的启动目标。')
    old = pending(oc)
    dest = oc/'DBNEXT.TXT'
    if action == 'clear':
        if old != 'default':
            guard()
            require(pending(oc) == old, '启动目标已被其他进程更改。')
            dest.unlink()
    else:
        stage = oc/('D' + uuid.uuid4().hex[:7] + '.TMP')
        with stage.open('xb') as out:
            out.write(REQUEST[action])
            out.flush()
            os.fsync(out.fileno())
        try:
            require(stage.read_bytes() == REQUEST[action], '临时文件校验失败。')
            guard()
            require(pending(oc) == old, '启动目标已被其他进程更改。')
            os.replace(stage, dest)
        finally:
            if stage.exists():
                stage.unlink()
    require(pending(oc) == ('default' if action == 'clear' else action), '回读启动目标失败。')


def run(profile, action):
    require(action in ('mac', 'win', 'clear', 'status'), '无效操作。')
    with mounted(profile, readonly=action == 'status') as (oc, guard):
        verify(oc, profile)
        if action == 'status':
            return pending(oc)
        change(oc, guard, action)
    # Reopen the same ESP read-only before reporting success or allowing a restart.
    with mounted(profile, readonly=True) as (oc, guard):
        verify(oc, profile)
        result = pending(oc)
        require(result == ('default' if action == 'clear' else action), '重挂载后标记校验失败。')
        return result


if __name__ == '__main__':
    try:
        os.umask(0o077)
        require(os.geteuid() == 0 and len(sys.argv) == 2, '需要管理员权限。')
        profile = json.loads(Path(__file__).with_name('profile.json').read_text())
        print(run(profile, sys.argv[1]))
    except Exception as error:
        print(str(error), file=sys.stderr)
        sys.exit(1)
