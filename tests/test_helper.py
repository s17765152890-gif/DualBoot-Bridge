import json
import pathlib
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from contextlib import contextmanager
import uuid

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]/'macOS'))
import helper as h

class RequestTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.oc = pathlib.Path(tmp.name)
        (self.oc/'Drivers').mkdir()
        for name in h.FILES:
            (self.oc/name).write_bytes(b'example')
        (self.oc/'DBMAP.BIN').write_bytes(b'DBMAP01\n'+uuid.uuid4().bytes_le+uuid.uuid4().bytes_le)
        self.path = self.oc/'DBNEXT.TXT'
        self.profile = dict(hashes={k:h.digest(self.oc/k) for k in h.FILES})
        self.modes = []
        @contextmanager
        def fixture(profile, readonly):
            self.modes.append(readonly)
            yield self.oc, lambda: None
        mocked = patch.object(h, 'mounted', fixture)
        mocked.start()
        self.addCleanup(mocked.stop)

    def do(self, op):
        return h.run(self.profile,op)

    def test_both_and_cancel(self):
        self.assertEqual(self.do('status'), 'default')
        self.assertEqual(self.modes,[True])
        for target in ('win','mac','win'):
            self.assertEqual(self.do(target),target)
            self.assertEqual(self.modes[-2:],[False,True])
            self.assertEqual(self.path.read_bytes(),('DB1:'+target.upper()+'\n').encode('ascii'))
            self.assertEqual(self.do('status'),target)
        self.assertEqual(self.do('clear'),'default')
        self.assertFalse(self.path.exists())
        self.assertEqual(self.do('clear'),'default')

    def test_reject_unknown_data(self):
        for token in (b'not mine', b'', b'DB1:WIN\n\n', b'DB1:XYZ\n'):
            self.path.write_bytes(token)
            for op in ['clear','win','status']:
                with self.assertRaises(RuntimeError):
                    self.do(op)
                self.assertEqual(self.path.read_bytes(),token)

    def test_guard_failure_preserves_previous(self):
        self.do('mac')
        def fail():
            raise OSError('unplugged')
        with self.assertRaises(OSError):
            h.change(self.oc,fail,'win')
        self.assertEqual(self.do('status'),'mac')
        self.assertFalse(list(self.oc.glob('*.TMP')))

    def test_changed_config_or_binary(self):
        for key in h.FILES:
            path = self.oc/key
            saved = path.read_bytes()
            path.write_bytes(b'changed')
            with self.assertRaises(RuntimeError):
                self.do('win')
            self.assertFalse(self.path.exists())
            path.write_bytes(saved)

    def test_unknown_action(self):
        with self.assertRaises(RuntimeError):
            self.do('tool')
        self.assertFalse(self.modes)

    def test_wrong_esp(self):
        disk = str(uuid.uuid4()).upper()
        profile = dict(DiskUUID=disk, VolumeUUID=str(uuid.uuid4()), VolumeName='TEST', Size=536870912,
                       PartitionMapPartitionOffset=1048576, MediaName='Test drive', DriveSize=1000000000)
        d = dict(profile, DeviceIdentifier='disk7s4', ParentWholeDisk='disk7',
                 Content='EFI', FilesystemType='msdos', Internal=True)
        parent = dict(MediaName=profile['MediaName'], Size=profile['DriveSize'])
        with patch.object(h,'info',side_effect=[d,parent]):
            self.assertEqual(h.identify(profile)['DeviceIdentifier'],'disk7s4')
        for key in ('DiskUUID','VolumeUUID','VolumeName','Size','PartitionMapPartitionOffset',
                    'Content','FilesystemType','Internal','DeviceIdentifier'):
            with patch.object(h,'info',side_effect=[dict(d,**{key:''}),parent]):
                with self.assertRaises(RuntimeError):
                    h.identify(profile)
        with patch.object(h,'info',side_effect=[d,dict(parent,MediaName='other')]):
            with self.assertRaises(RuntimeError):
                h.identify(profile)

if __name__ == '__main__':
    unittest.main()
