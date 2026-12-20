#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
tmp=$(mktemp -d)
trap 'rm -f "$tmp/policy.inc" "$tmp/test"; rmdir "$tmp"' EXIT
# Compile the actual decision logic against host shims. The graphics loop is tested in OVMF.
sed -n '/^#define NORMAL_SEC/,/^ClearLabel (VOID)/p' ../Firmware/Bridge.c | sed '$d' | sed '$d' > "$tmp/policy.inc"
clang -std=c11 -O1 -Wall -Wextra -Wno-unused-variable -Werror -fsanitize=address,undefined \
  -fno-sanitize-recover=all -I"$tmp" picker.c -o "$tmp/test"
"$tmp/test"
