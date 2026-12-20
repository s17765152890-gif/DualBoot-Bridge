"""Integrate with a disposable OpenCorePkg 1.0.9 source tree, plain or with a custom background."""
from pathlib import Path
import sys

here = Path(__file__).resolve().parent
root = Path(sys.argv[1]) / 'Platform' / 'OpenCanopy'
files = {name: (root/name).read_text() for name in ('OpenCanopy.c', 'OcBootstrap.c', 'OpenCanopy.inf')}
if any((root/name).exists() for name in ['Bridge.h', 'Bridge.c']):
    raise SystemExit('Use a fresh source tree (Bridge already present).')

def change(name, old, new, count=1):
    if files[name].count(old) != count:
        raise SystemExit('Unsupported OpenCanopy source: ' + name + ' / ' + old[:60])
    files[name] = files[name].replace(old, new)

inf, oc, boot = 'OpenCanopy.inf', 'OpenCanopy.c', 'OcBootstrap.c'
change(inf, '[Sources]\n', '[Sources]\n  Bridge.c\n  Bridge.h\n')
for lib in ['OcFileLib', 'DevicePathLib', 'PrintLib']:
    if '  '+lib+'\n' not in files[inf]:
        change(inf,'[LibraryClasses]\n','[LibraryClasses]\n  '+lib+'\n')
for f in (oc, boot):
    change(f, '#include "GuiApp.h"', '#include "GuiApp.h"\n#include "Bridge.h"')
change(boot, 'STATIC GUI_DRAWING_CONTEXT              mDrawContext;',
       'STATIC OC_STORAGE_CONTEXT               *mBridgeStorage;\nSTATIC GUI_DRAWING_CONTEXT              mDrawContext;')
change(boot, '  Context->ShowMenu         =', '  mBridgeStorage = Storage;\n  Context->ShowMenu         =')
change(boot, '  *ChosenBootEntry = NULL;', '  UINT8 DbIndex;\n\n  *ChosenBootEntry = NULL;')
change(boot, '  mDrawContext.TimeOutSeconds = BootContext->PickerContext->TimeoutSeconds;',
       '  DbIndex = DbStart (mBridgeStorage, BootContext, BootEntries, &mDrawContext);')
change(boot, '    (UINT8)BootContext->DefaultEntry->EntryIndex - 1', '    DbIndex')
change(boot, '(BootContext->PickerContext->TimeoutSeconds > 0) && (BootContext->DefaultEntry->EntryIndex - 1 == Index)',
       '(mDrawContext.TimeOutSeconds > 0) && (DbIndex == Index)')
change(boot, '  ASSERT (mGuiContext.BootEntry != NULL || mGuiContext.Refresh);',
       '  DbEnd (mGuiContext.Refresh);\n  ASSERT (mGuiContext.BootEntry != NULL || mGuiContext.Refresh);')
change(oc, 'mDrawRequests[6]', 'mDrawRequests[10]')
change(oc, '                          mDrawRequests[Index].Height,\n                          DrawContext->Screen.Opacity\n                          );',
       '''                          mDrawRequests[Index].Height,
                          DrawContext->Screen.Opacity
                          );
    DbPaint (DrawContext, mScreenBuffer, mDrawRequests[Index].X, mDrawRequests[Index].Y,
             mDrawRequests[Index].Width, mDrawRequests[Index].Height);''')
for kind in ('pointer','key'):
    change(oc, '        // If detected '+kind+' press then disable menu timeout\n        //\n        if (DrawContext->TimeOutSeconds > 0) {',
           '        // Reset the picker idle window after direct input.\n        //\n        if (!DbInput (DrawContext, &LoopStartTsc) && (DrawContext->TimeOutSeconds > 0)) {')
change(oc, '    ++DrawContext->FrameTime;', '''    if (mNumValidDrawReqs + 1 < ARRAY_SIZE (mDrawRequests)) {
      DbTick (DrawContext, GetTimeInNanoSecond (AsmReadTsc () - LoopStartTsc));
    }
    ++DrawContext->FrameTime;''')
change(oc, '    // Exit early if reach timer timeout and timer isn\'t disabled due to key event',
       '    // Only a mapped operating system can be started automatically.')
change(oc, '    if (  (DrawContext->TimeOutSeconds > 0)\n       && (GetTimeInNanoSecond',
       '    if (  (DrawContext->TimeOutSeconds > 0)\n       && DbCanBoot (DrawContext)\n       && (GetTimeInNanoSecond')
for name in ('Bridge.h', 'Bridge.c'):
    files[name] = (here/name).read_text()
for name, text in files.items():
    (root/name).write_text(text)
