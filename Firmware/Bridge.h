// SPDX-License-Identifier: BSD-3-Clause
#ifndef DUAL_BOOT_BRIDGE_H
#define DUAL_BOOT_BRIDGE_H
#include <Library/OcStorageLib.h>
#include "OpenCanopy.h"
UINT8 DbStart (OC_STORAGE_CONTEXT *Storage, OC_BOOT_CONTEXT *Boot,
               OC_BOOT_ENTRY **Entries, GUI_DRAWING_CONTEXT *Draw);
BOOLEAN DbInput (GUI_DRAWING_CONTEXT *Draw, UINT64 *Start);
VOID DbTick (GUI_DRAWING_CONTEXT *Draw, UINT64 ElapsedNs);
VOID DbPaint (GUI_DRAWING_CONTEXT *Draw, EFI_GRAPHICS_OUTPUT_BLT_PIXEL *Screen,
              UINT32 X, UINT32 Y, UINT32 W, UINT32 H);
BOOLEAN DbCanBoot (GUI_DRAWING_CONTEXT *Draw);
VOID DbEnd (BOOLEAN Refresh);
#endif
