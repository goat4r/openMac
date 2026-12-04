using System;
using System.Runtime.InteropServices;
using Dzmac.Core;

namespace Dzmac.Tests
{
    [TestClass]
    [DoNotParallelize]
    public class DeviceStateChangerTests
    {
        private Func<string, uint, uint, int> _saved = null!;

        [TestInitialize]
        public void Save() => _saved = DeviceStateChanger.ChangeStateImpl;

        [TestCleanup]
        public void Restore() => DeviceStateChanger.ChangeStateImpl = _saved;

        [TestMethod]
        public void TryDisableGlobal_UsesTmacDisableAndGlobalScope()
        {
            string? seenId = null;
            uint seenState = 0, seenScope = 0;
            DeviceStateChanger.ChangeStateImpl = (id, state, scope) => { seenId = id; seenState = state; seenScope = scope; return 0; };

            var ok = DeviceStateChanger.TryDisableGlobal(@"PCI\VEN_8086&DEV_100E\3&1", out var error);

            Assert.IsTrue(ok);
            Assert.AreEqual(0, error);
            Assert.AreEqual(@"PCI\VEN_8086&DEV_100E\3&1", seenId);
            Assert.AreEqual(2u, seenState, "DICS_DISABLE");
            Assert.AreEqual(1u, seenScope, "DICS_FLAG_GLOBAL, not the config-specific scope Win32_NetworkAdapter.Disable uses");
        }

        [TestMethod]
        public void TryDisableGlobal_ReportsFailureSoCallerFallsBackToWmi()
        {
            DeviceStateChanger.ChangeStateImpl = (_, _, _) => unchecked((int)0xE0000235); // ERROR_IN_WOW64

            Assert.IsFalse(DeviceStateChanger.TryDisableGlobal(@"PCI\X\1", out var error));
            Assert.AreEqual(unchecked((int)0xE0000235), error);
        }

        [DataTestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("  ")]
        public void TryDisableGlobal_WithoutInstanceId_DoesNotCallSetupApi(string? id)
        {
            var called = false;
            DeviceStateChanger.ChangeStateImpl = (_, _, _) => { called = true; return 0; };

            Assert.IsFalse(DeviceStateChanger.TryDisableGlobal(id, out _));
            Assert.IsFalse(called);
        }

        [TestMethod]
        public void BuildParams_MatchesSpPropChangeParamsLayout()
        {
            var p = DeviceStateChanger.BuildParams(DeviceStateChanger.DicsDisable, DeviceStateChanger.DicsFlagGlobal);

            Assert.AreEqual(8u, p.CbSize);
            Assert.AreEqual(0x12u, p.InstallFunction, "DIF_PROPERTYCHANGE");
            Assert.AreEqual(2u, p.StateChange);
            Assert.AreEqual(1u, p.Scope);
            Assert.AreEqual(0u, p.HwProfile);
            Assert.AreEqual(20, Marshal.SizeOf(typeof(DeviceStateChanger.SpPropChangeParams)));
        }
    }
}
