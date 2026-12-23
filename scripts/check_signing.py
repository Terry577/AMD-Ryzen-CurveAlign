# SPDX-License-Identifier: GPL-3.0-only
"""Check the Windows release gates without creating a certificate or publishing files."""
import os
from pathlib import Path
from types import SimpleNamespace
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

import sign_windows as signing
from distribution import ROOT, SOURCE, digest, unpack


class SigningChecks(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.path = ROOT / "dist" / signing.WINDOWS
        cls.sha = digest(cls.path.read_bytes())
        cls.items = signing.load_verified(cls.path, cls.sha)
        cls.exe = cls.items[signing.EXE]

    def test_reviewed_hash_required(self):
        with self.assertRaisesRegex(ValueError, "reviewed SHA-256"):
            signing.load_verified(self.path, "0" * 64)

    def test_unchanged_executable_rejected(self):
        with self.assertRaisesRegex(ValueError, "did not change"):
            signing.repack(self.items, self.exe)

    def test_packaging_only(self):
        # This in-memory fixture exercises ZIP bookkeeping only. It has no signature.
        sample = self.exe + b"packaging-test"
        result = unpack(signing.repack(self.items, sample))
        self.assertEqual(result[SOURCE], self.items[SOURCE])
        self.assertEqual(result[signing.EXE], sample)
        self.assertEqual(result[signing.EXE + ".sha256"].decode().split(), [digest(sample), signing.EXE])
        self.assertEqual({k for k in result if result[k] != self.items[k]},
                         {signing.EXE, signing.EXE + ".sha256", "manifest.json"})

    def test_verification_failure_stops_output(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            tool = root / "signtool.exe"
            tool.touch()
            args = SimpleNamespace(package=self.path, sha256=self.sha, signtool=tool,
                machine_store=False, thumbprint="1" * 40,
                timestamp_url="https://example.invalid", verify_only=False, output=root / "signed")
            with patch.object(sys, "platform", "win32"), patch.object(signing, "sign"), \
                 patch.object(signing, "verify_signature", side_effect=subprocess.CalledProcessError(1, "verify")):
                with self.assertRaises(subprocess.CalledProcessError):
                    signing.run(args)
            self.assertFalse(args.output.exists())

    @unittest.skipUnless(sys.platform == "win32", "Windows SDK required")
    def test_unsigned_candidate(self):
        tool = sdk_sign_tool()
        with tempfile.TemporaryDirectory() as tmp:
            unsigned = Path(tmp) / signing.EXE
            unsigned.write_bytes(self.exe)
            with self.assertRaises(subprocess.CalledProcessError):
                signing.verify_signature(unsigned, tool, "0" * 40)


def sdk_sign_tool():
    sdk = Path(os.environ["ProgramFiles(x86)"]) / "Windows Kits/10/bin"
    tools = sorted(sdk.glob("10.*/x64/signtool.exe"))
    if not tools:
        raise unittest.SkipTest("Windows SDK SignTool not installed")
    return tools[-1]


@unittest.skipUnless(sys.platform == "win32", "Windows SDK required")
class WindowsTrustChecks(unittest.TestCase):
    def test_windows_authenticode(self):
        # A Microsoft-signed tool supplies a real positive fixture without test keys.
        tool = sdk_sign_tool()
        command = "(Get-AuthenticodeSignature -LiteralPath $env:CURVEALIGN_VERIFY_FILE).SignerCertificate.Thumbprint"
        expected = signing.powershell_signature(command, tool, capture=True).stdout.decode("ascii").strip()
        self.assertRegex(expected, r"^[A-Fa-f0-9]{40}$")
        signing.verify_signature(tool, tool, expected)
        with self.assertRaises(subprocess.CalledProcessError):
            signing.verify_signature(tool, tool, "0" * 40)


if __name__ == "__main__":
    unittest.main()
