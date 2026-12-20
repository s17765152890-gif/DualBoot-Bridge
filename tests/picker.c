// SPDX-License-Identifier: BSD-3-Clause
// Host stubs for testing the policy and the EFI-file consume path. No disk I/O.
#include <assert.h>
#include <stdint.h>
#include <stddef.h>
#include <string.h>
#include <stdio.h>
#define STATIC static
#define BOOLEAN int
#define CHAR8 char
#define UINT8 uint8_t
#define UINT32 uint32_t
#define UINT64 uint64_t
#define UINTN size_t
#define VOID void
#define TRUE 1
#define FALSE 0
#define CONST const
#define MAX_UINT32 UINT32_MAX
#define CompareMem memcmp
#define AsmReadTsc() 1234ULL
#define EFI_FILE_MODE_READ 1
#define EFI_FILE_MODE_WRITE 2
#define EFI_SUCCESS 0
#define EFI_NOT_FOUND 2
#define OC_BOOT_APPLE_OS 2
#define OC_BOOT_WINDOWS 32
#define SIGNATURE_TYPE_GUID 2
#define MEDIA_DEVICE_PATH 4
#define MEDIA_HARDDRIVE_DP 1
#define DevicePathType(p) ((p)->type)
#define DevicePathSubType(p) ((p)->sub)
#define DevicePathNodeLength(p) (sizeof(*(p)))
#define IsDevicePathEnd(p) (!(p)->type)
#define NextDevicePathNode(p) ((p)+1)
typedef int EFI_STATUS;
typedef struct File {
  int (*Read)(struct File *,size_t *,void *);
  int (*Close)(struct File *);
  int (*Delete)(struct File *);
  const char *bytes;
  size_t length;
} EFI_FILE_PROTOCOL;
typedef struct { EFI_FILE_PROTOCOL *Storage; int HasVault; } OC_STORAGE_CONTEXT;
typedef struct { unsigned type, sub, SignatureType; unsigned char Signature[16]; } HARDDRIVE_DEVICE_PATH;
typedef HARDDRIVE_DEVICE_PATH EFI_DEVICE_PATH_PROTOCOL;
typedef struct {
  int IsAppleInstaller, IsExternal, IsCustom, IsFolder;
  void *SystemAction;
  EFI_DEVICE_PATH_PROTOCOL *DevicePath;
  unsigned Type, EntryIndex;
} OC_BOOT_ENTRY;
typedef struct { OC_BOOT_ENTRY *DefaultEntry; unsigned BootEntryCount; } OC_BOOT_CONTEXT;
typedef struct { OC_BOOT_ENTRY *BootEntry; int Refresh, ReadyToBoot; } GUI;
typedef struct { GUI *GuiContext; unsigned TimeOutSeconds; } GUI_DRAWING_CONTEXT;
typedef int GUI_IMAGE;
static int exists, delStatus, keepAfterDelete;
static int readFile(EFI_FILE_PROTOCOL *f,size_t *n,void *p) {
  assert(*n == f->length); memcpy(p,f->bytes,*n); return 0;
}
static int closeFile(EFI_FILE_PROTOCOL *f) { (void)f; return 0; }
static int deleteFile(EFI_FILE_PROTOCOL *f) {
  (void)f;
  if (!delStatus && !keepAfterDelete) exists=0;
  return delStatus;
}
static char mapBytes[40]="DBMAP01\n";
static EFI_FILE_PROTOCOL mapFile={readFile,closeFile,NULL,mapBytes,40};
static EFI_FILE_PROTOCOL request={readFile,closeFile,deleteFile,"DB1:WIN\n",8};
static int OcSafeFileOpen(EFI_FILE_PROTOCOL *root,EFI_FILE_PROTOCOL **out,const wchar_t *name,int flags,int attr) {
  (void)root; (void)flags; (void)attr;
  if(name[2]=='M') { *out=&mapFile; return 0; }
  if(!exists) return EFI_NOT_FOUND;
  *out=&request;
  return 0;
}
static int OcGetFileSize(EFI_FILE_PROTOCOL *file,unsigned *size) { *size=(unsigned)file->length; return 0; }
static int IsZeroBuffer(const unsigned char *p,int n) { while(n--)if(*p++)return 0;return 1; }
#include "policy.inc"
int main(void) {
  HARDDRIVE_DEVICE_PATH paths[3]={{4,1,2,{1}},{4,1,2,{2}},{0,0,0,{0}}};
  mapBytes[8]=1;mapBytes[24]=2;
  OC_BOOT_ENTRY mac={.DevicePath=paths,.Type=2,.EntryIndex=3};
  OC_BOOT_ENTRY win={.DevicePath=paths+1,.Type=32,.EntryIndex=1};
  OC_BOOT_ENTRY tool={.EntryIndex=2}, second=mac;
  OC_BOOT_ENTRY *entries[]={&win,&tool,&mac,&second};
  OC_BOOT_CONTEXT ctx={&tool,3};
  OC_STORAGE_CONTEXT store={&mapFile,0};
  GUI gui={&mac,0,0};
  GUI_DRAWING_CONTEXT draw={&gui,0};
  UINT64 clock=0;
  #define START() (mSeen=0,DbStart(&store,&ctx,entries,&draw))
  assert(START()==2 && draw.TimeOutSeconds==300);
  exists=1;
  assert(START()==0 && draw.TimeOutSeconds==10 && !exists);
  assert(START()==2 && draw.TimeOutSeconds==300);
  request.bytes="DB1:MAC\n";exists=1;
  assert(START()==2 && draw.TimeOutSeconds==10 && !exists);
  assert(DbCanBoot(&draw)); gui.BootEntry=&win;
  assert(DbInput(&draw,&clock) && clock==1234 && draw.TimeOutSeconds==300);
  gui.BootEntry=&tool;
  assert(DbInput(&draw,&clock) && !draw.TimeOutSeconds && !DbCanBoot(&draw));
  gui.BootEntry=&mac;
  assert(DbInput(&draw,&clock) && draw.TimeOutSeconds==300);
  request.bytes="DB1:BAD\n";exists=1;
  assert(START()==2 && draw.TimeOutSeconds==300 && exists);
  request.bytes="DB1:WIN\n";request.length=7;
  assert(START()==2 && draw.TimeOutSeconds==300 && exists);
  request.length=8; delStatus=1;
  assert(START()==2 && draw.TimeOutSeconds==300 && exists);
  delStatus=0;keepAfterDelete=1;
  assert(START()==2 && draw.TimeOutSeconds==300 && exists);
  keepAfterDelete=0;win.IsExternal=1;
  assert(START()==2 && draw.TimeOutSeconds==300 && !exists);
  win.IsExternal=0;mac.IsAppleInstaller=1;
  assert(START()==1 && draw.TimeOutSeconds==0 && !DbCanBoot(&draw));
  mac.IsAppleInstaller=0; ctx.BootEntryCount=4;
  assert(START()==1 && draw.TimeOutSeconds==0 && !DbCanBoot(&draw));
  ctx.BootEntryCount=3;mapBytes[24]=1;
  assert(START()==1 && !draw.TimeOutSeconds);
  mapBytes[24]=2; mReturned=1;
  assert(START()==1 && !draw.TimeOutSeconds);
  puts("PASS selection, one-shot, reset, malformed, delete warning, duplicate, external, installer, return");
}
