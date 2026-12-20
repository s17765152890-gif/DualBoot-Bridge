// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.Reflection;
using System.Runtime.Versioning;
[assembly: TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyProduct("DualBoot Bridge")]
[assembly: AssemblyTitle("DualBoot Bridge")]
[assembly: AssemblyVersion("0.2.1.0")]
[assembly: AssemblyFileVersion("0.2.1.0")]

namespace DualBootBridge
{
    internal static class BootRuntime
    {
        internal static void Configure()
        {
            // Volume GUID paths use the extended Win32 namespace, even on .NET Framework.
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        }
    }
}
