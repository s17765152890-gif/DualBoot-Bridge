"""Generate private data from an unmounted test ESP and the three prepared files."""
import sys
from pathlib import Path
import json
import uuid
from helper import FILES, digest, info, identify, require

def profile(disk, staged):
    d = info(disk)
    parent = info(d['ParentWholeDisk'])
    p = {field: d[field] for field in ('DiskUUID','VolumeUUID','PartitionMapPartitionOffset','Size','VolumeName')}
    p.update(MediaName=parent['MediaName'], DriveSize=parent['Size'])
    require(not identify(p).get('MountPoint'), 'Unmount the test ESP first')
    p['hashes'] = {key: digest(staged/key) for key in FILES}
    return p

if __name__ == '__main__':
    if len(sys.argv) != 5:
        raise SystemExit('profile.py TEST_ESP_GUID MAC_CONTAINER_GPT_GUID WINDOWS_ESP_GUID STAGING_OC_DIR')
    _, esp, mac, win, path = sys.argv
    ids = [uuid.UUID(key) for key in (esp, mac, win)]
    require(len(set(ids)) == 3 and all(u.int for u in ids), 'Three distinct GPT IDs required')
    dest = Path(path).resolve()
    require((dest/'Drivers/OpenCanopy.efi').is_file() and (dest/'config.plist').is_file(), 'Missing staged files')
    with (dest/'DBMAP.BIN').open('xb') as f:
        f.write(b'DBMAP01\n' + ids[1].bytes_le + ids[2].bytes_le)
    with (dest.parent/'profile.json').open('x') as f:
        json.dump(profile(esp, dest), f, indent=2)
