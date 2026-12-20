// SPDX-License-Identifier: BSD-3-Clause
// Scope: only the system picker. No paths or executable names from the request.
#include <Uefi.h>
#include <Library/BaseLib.h>
#include <Library/BaseMemoryLib.h>
#include <Library/DevicePathLib.h>
#include <Library/MemoryAllocationLib.h>
#include <Library/OcFileLib.h>
#include <Library/PrintLib.h>
#include "Bridge.h"
#include "GuiApp.h"

#define NORMAL_SEC 300U
#define QUICK_SEC   10U
#define REQUEST L"DBNEXT.TXT"

typedef enum { None, Mac, Win } DB_OS;
STATIC OC_BOOT_ENTRY *mMac, *mWin;
STATIC BOOLEAN mActive, mSeen, mReturned;
STATIC DB_OS mKeep;
STATIC GUI_IMAGE mLabel;
STATIC UINT32 mLeft, mTop, mWidth, mHeight, mSeconds;
STATIC DB_OS mTarget;

STATIC BOOLEAN
ReadExact (EFI_FILE_PROTOCOL *File, VOID *Buf, UINT32 Size)
{
  UINT32 Actual;
  UINTN N;
  N = Size;
  return OcGetFileSize (File, &Actual) == EFI_SUCCESS && Actual == Size &&
         File->Read (File, &N, Buf) == EFI_SUCCESS && N == Size;
}

STATIC BOOLEAN
ReadMap (OC_STORAGE_CONTEXT *Storage, UINT8 *Map)
{
  EFI_FILE_PROTOCOL *File;
  BOOLEAN Valid;
  if (Storage == NULL || Storage->Storage == NULL || Storage->HasVault ||
      OcSafeFileOpen (Storage->Storage, &File, L"DBMAP.BIN", EFI_FILE_MODE_READ, 0) != EFI_SUCCESS) {
    return FALSE;
  }
  Valid = ReadExact (File, Map, 40) && CompareMem (Map, "DBMAP01\n", 8) == 0 &&
          !IsZeroBuffer (Map+8, 16) && !IsZeroBuffer (Map+24, 16) &&
          CompareMem (Map+8, Map+24, 16) != 0;
  File->Close (File);
  return Valid;
}

STATIC DB_OS
Consume (EFI_FILE_PROTOCOL *Root)
{
  CHAR8 Data[8];
  EFI_FILE_PROTOCOL *File;
  EFI_STATUS Status;
  DB_OS Request;
  if (OcSafeFileOpen (Root, &File, REQUEST, EFI_FILE_MODE_READ | EFI_FILE_MODE_WRITE, 0) != EFI_SUCCESS) {
    return None;
  }
  Request = None;
  if (ReadExact (File, Data, sizeof (Data))) {
    if (CompareMem (Data, "DB1:MAC\n", 8) == 0) {
      Request = Mac;
    } else if (CompareMem (Data, "DB1:WIN\n", 8) == 0) {
      Request = Win;
    }
  }
  if (Request == None) {
    File->Close (File);
    return None;
  }
  // Delete closes File even on EFI_WARN_DELETE_FAILURE. Require an exact success.
  if (File->Delete (File) != EFI_SUCCESS) {
    return None;
  }
  Status = OcSafeFileOpen (Root, &File, REQUEST, EFI_FILE_MODE_READ, 0);
  if (Status == EFI_SUCCESS) {
    File->Close (File);
  }
  return Status == EFI_NOT_FOUND ? Request : None;
}

STATIC DB_OS
Identify (OC_BOOT_ENTRY *Entry, CONST UINT8 *Map)
{
  EFI_DEVICE_PATH_PROTOCOL *Node;
  HARDDRIVE_DEVICE_PATH *Hd;
  if (Entry == NULL || Entry->IsAppleInstaller || Entry->IsExternal ||
      Entry->IsCustom || Entry->IsFolder || Entry->SystemAction != NULL ||
      Entry->DevicePath == NULL || (Entry->Type != OC_BOOT_APPLE_OS && Entry->Type != OC_BOOT_WINDOWS)) {
    return None;
  }
  for (Node = Entry->DevicePath; !IsDevicePathEnd (Node); Node = NextDevicePathNode (Node)) {
    if (DevicePathType (Node) == MEDIA_DEVICE_PATH && DevicePathSubType (Node) == MEDIA_HARDDRIVE_DP &&
        DevicePathNodeLength (Node) == sizeof (HARDDRIVE_DEVICE_PATH)) {
      Hd = (HARDDRIVE_DEVICE_PATH *)Node;
      if (Hd->SignatureType != SIGNATURE_TYPE_GUID) {
        return None;
      }
      if (Entry->Type == OC_BOOT_APPLE_OS && CompareMem (Hd->Signature, Map+8, 16) == 0) {
        return Mac;
      }
      if (Entry->Type == OC_BOOT_WINDOWS && CompareMem (Hd->Signature, Map+24, 16) == 0) {
        return Win;
      }
      return None;
    }
  }
  return None;
}

STATIC DB_OS
Selected (GUI_DRAWING_CONTEXT *Draw)
{
  OC_BOOT_ENTRY *Item;
  Item = Draw->GuiContext->BootEntry;
  if (Item == NULL) {
    return None;
  }
  return Item == mMac ? Mac : (Item == mWin ? Win : None);
}

UINT8
DbStart (OC_STORAGE_CONTEXT *Storage, OC_BOOT_CONTEXT *Boot, OC_BOOT_ENTRY **Entries, GUI_DRAWING_CONTEXT *Draw)
{
  UINT8 Map[40];
  UINTN I, MacCount, WinCount;
  DB_OS Request, Kind;
  OC_BOOT_ENTRY *Choice;
  mActive = FALSE;
  mMac = mWin = NULL;
  Draw->TimeOutSeconds = 0;
  if (!ReadMap (Storage, Map) || Boot->BootEntryCount > 255 || mReturned) {
    return (UINT8)(Boot->DefaultEntry->EntryIndex - 1);
  }
  MacCount = WinCount = 0;
  for (I = 0; I < Boot->BootEntryCount; I++) {
    Kind = Identify (Entries[I], Map);
    if (Kind == Mac) {
      ++MacCount;
      mMac = Entries[I];
    } else if (Kind == Win) {
      ++WinCount;
      mWin = Entries[I];
    }
  }
  if (MacCount != 1) {
    mMac = NULL;
  }
  if (WinCount != 1) {
    mWin = NULL;
  }
  Request = mSeen ? None : Consume (Storage->Storage);
  mSeen = TRUE;
  Choice = (Request == Win && mWin != NULL) ? mWin : mMac;
  if (mKeep == Win && mWin != NULL) {
    Choice = mWin;
  }
  mKeep = None;
  mActive = TRUE;
  mTarget = None;
  mSeconds = MAX_UINT32;
  if (Choice == NULL) {
    return (UINT8)(Boot->DefaultEntry->EntryIndex - 1);
  }
  Draw->TimeOutSeconds = ((Request == Win && Choice == mWin) || Request == Mac) ? QUICK_SEC : NORMAL_SEC;
  return (UINT8)(Choice->EntryIndex - 1);
}

BOOLEAN
DbCanBoot (GUI_DRAWING_CONTEXT *Draw)
{
  return mActive && Selected (Draw) != None && !Draw->GuiContext->Refresh && !Draw->GuiContext->ReadyToBoot;
}

BOOLEAN
DbInput (GUI_DRAWING_CONTEXT *Draw, UINT64 *Start)
{
  if (!mActive) {
    return FALSE;
  }
  *Start = AsmReadTsc ();
  Draw->TimeOutSeconds = Selected (Draw) == None ? 0 : NORMAL_SEC;
  return TRUE;
}

STATIC VOID
ClearLabel (VOID)
{
  if (mLabel.Buffer != NULL) {
    FreePool (mLabel.Buffer);
    ZeroMem (&mLabel, sizeof (mLabel));
  }
}

VOID
DbTick (GUI_DRAWING_CONTEXT *Draw, UINT64 ElapsedNs)
{
  UINT32 Seconds, Passed, Scale;
  DB_OS Os;
  CHAR16 Text[40];
  if (!mActive || Draw->GuiContext->Refresh || Draw->GuiContext->ReadyToBoot) {
    return;
  }
  Os = Selected (Draw);
  Passed = (UINT32)DivU64x32 (ElapsedNs, 1000000000U);
  Seconds = Draw->TimeOutSeconds > Passed ? Draw->TimeOutSeconds - Passed : 0;
  if (Seconds == mSeconds && Os == mTarget) {
    return;
  }
  mSeconds = Seconds;
  mTarget = Os;
  ClearLabel ();
  Scale = Draw->Scale;
  mWidth = 144 * Scale;
  mHeight = 30 * Scale;
  mTop = Draw->Screen.Height / 2 + 146 * Scale;
  if (Scale < 1 || Scale > 2 || Draw->Screen.Width < mWidth ||
      mTop + mHeight + 112 * Scale > Draw->Screen.Height) {
    return;
  }
  mLeft = (Draw->Screen.Width - mWidth) / 2;
  GuiRequestDraw (mLeft, mTop, mWidth, mHeight);
  if (Os == None || Draw->TimeOutSeconds == 0) {
    UnicodeSPrint (Text, sizeof (Text), L"Manual selection");
  } else {
    UnicodeSPrint (Text, sizeof (Text), L"%s   %02u:%02u", Os == Win ? L"Windows" : L"macOS", Seconds/60, Seconds%60);
  }
  if (!GuiGetLabel (&mLabel, &Draw->GuiContext->FontContext, Text, StrLen (Text), FALSE) ||
      mLabel.Width > mWidth || mLabel.Height > mHeight) {
    ClearLabel ();
  }
}

VOID
DbPaint (GUI_DRAWING_CONTEXT *Draw, EFI_GRAPHICS_OUTPUT_BLT_PIXEL *Screen,
         UINT32 X, UINT32 Y, UINT32 W, UINT32 H)
{
  UINT32 Row, Col, L, T, R, Dx, Dy, Right, Bottom;
  EFI_GRAPHICS_OUTPUT_BLT_PIXEL *P;
  if (!mActive || !mLabel.Buffer || X >= mLeft+mWidth || Y >= mTop+mHeight ||
      X+W <= mLeft || Y+H <= mTop) {
    return;
  }
  // Composite inside each dirty rectangle only. Never re-blend yesterday's pixels.
  R = mHeight / 2;
  Right = MIN (X+W, mLeft+mWidth);
  Bottom = MIN (Y+H, mTop+mHeight);
  for (Row = MAX (Y,mTop); Row < Bottom; ++Row) {
    Dy = Row < mTop+R ? mTop+R-Row-1 : Row-(mTop+R);
    for (Col = MAX (X,mLeft); Col < Right; ++Col) {
      Dx = Col < mLeft+R ? mLeft+R-Col-1 : (Col >= mLeft+mWidth-R ? Col-(mLeft+mWidth-R) : 0);
      if (Dx*Dx+Dy*Dy > R*R) {
        continue;
      }
      P = &Screen[Row * Draw->Screen.Width + Col];
      P->Blue  = (UINT8)(P->Blue * 3 / 8 + 18);
      P->Green = (UINT8)(P->Green * 3 / 8 + 13);
      P->Red   = (UINT8)(P->Red * 3 / 8 + 9);
    }
  }
  L = mLeft + (mWidth-mLabel.Width)/2;
  T = mTop + (mHeight-mLabel.Height)/2;
  if (X < L+mLabel.Width && Y < T+mLabel.Height && X+W > L && Y+H > T) {
    GuiDrawToBuffer (&mLabel, 255, Draw, L, T, MAX (X,L)-L, MAX (Y,T)-T,
                     MIN (X+W,L+mLabel.Width)-MAX (X,L), MIN (Y+H,T+mLabel.Height)-MAX (Y,T));
  }
}

VOID
DbEnd (BOOLEAN Refresh)
{
  mKeep = Refresh ? mTarget : None;
  mReturned = !Refresh;
  mActive = FALSE;
  mMac = mWin = NULL;
  ClearLabel ();
}
