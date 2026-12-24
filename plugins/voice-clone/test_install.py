"""The installation without a network, a GPU or a speech model: who may start it, and with which arguments pip is called."""
import hashlib
import importlib.util
import io
import json
import re
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock, patch

spec = importlib.util.spec_from_file_location("voice_install_worker", Path(__file__).with_name("worker.py"))
worker = importlib.util.module_from_spec(spec)
spec.loader.exec_module(worker)


def request(**more):
    return dict({"model": "chatterbox", "autoDetect": False, "modelRoot": "/nowhere"}, **more)


class Install(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.data = Path(folder.name)
        self.calls = []
        for item in (
            patch.object(worker, "data_folder", lambda: self.data),
            patch.object(worker, "has_nvidia_gpu", lambda: False),
            patch.object(worker, "install_dependencies", self.calls.append),
            patch.object(worker, "progress", Mock()),
            patch.object(worker.importlib.util, "find_spec", lambda name: None),
            patch.dict(sys.modules, {"torch": SimpleNamespace(cuda=SimpleNamespace(is_available=lambda: False))}),
        ):
            item.start()
            self.addCleanup(item.stop)

    def inside(self, model="chatterbox"):
        """As if this process already runs in the environment of the engine."""
        return patch.object(worker.sys, "prefix", str(worker.environment_folder(model)))

    def test_nothing_is_made_or_installed_before_a_person_allowed_it(self):
        for allowed in (None, False, "true", 1):
            with patch.object(worker.venv, "EnvBuilder") as builder, patch.object(worker.subprocess, "run") as run:
                with self.assertRaisesRegex(SystemExit, "allowDownloads"):
                    worker.ensure_dependencies("chatterbox", False, request(allowDownloads=allowed))
                builder.assert_not_called()
                run.assert_not_called()
            with self.inside(), self.assertRaisesRegex(SystemExit, "allowDownloads"):
                worker.ensure_dependencies("chatterbox", False, request(allowDownloads=allowed))
        self.assertEqual([], self.calls)

    def test_every_pip_call_takes_only_files_with_a_known_hash(self):
        with self.inside(), patch.object(worker, "check_python"):
            worker.ensure_dependencies("chatterbox", False, request(allowDownloads=True))
        self.assertEqual(2, len(self.calls))
        for call in self.calls:
            self.assertEqual(["--require-hashes", "--no-deps", "--only-binary", ":all:"], call[:4])
            self.assertEqual("-r", call[-2])
        self.assertEqual("chatterbox.txt", Path(self.calls[1][-1]).name)

    def test_an_nvidia_card_gets_the_cuda_builds_first(self):
        torch = SimpleNamespace(cuda=SimpleNamespace(is_available=Mock(side_effect=[False, True])))
        with self.inside(), patch.object(worker, "check_python"), patch.object(worker, "has_nvidia_gpu", lambda: True), patch.dict(sys.modules, {"torch": torch}):
            worker.ensure_dependencies("chatterbox", False, request(allowDownloads=True))
        self.assertEqual("cuda.txt", Path(self.calls[0][-1]).name)
        self.assertIn("https://download.pytorch.org/whl/cu124", self.calls[0])
        self.assertNotIn("--index-url", self.calls[-1])

    def test_an_environment_that_is_ready_is_used_without_a_question(self):
        old = worker.python_of(self.data / "venv")
        old.parent.mkdir(parents=True)
        old.write_text("")
        with patch.object(worker.subprocess, "run", return_value=SimpleNamespace(returncode=0)) as run, self.assertRaises(SystemExit) as end:
            worker.ensure_dependencies("chatterbox", False, request())
        self.assertEqual(0, end.exception.code)
        self.assertEqual([str(old)] * 2, [call.args[0][0] for call in run.call_args_list])   # the check, then the render
        self.assertIn("--check", run.call_args_list[0].args[0])

    def test_the_check_installs_nothing(self):
        with patch.object(worker.sys, "stdin", io.StringIO(json.dumps(request(allowDownloads=True)))), self.inside(), self.assertRaises(SystemExit) as end:
            worker.check()
        self.assertEqual(1, end.exception.code)
        self.assertEqual([], self.calls)

    def test_a_python_without_files_in_the_lists_is_named(self):
        for wrong in ((3, 10), (3, 14)):
            with patch.object(worker.sys, "version_info", wrong), self.assertRaisesRegex(SystemExit, "3.11 to 3.13"):
                worker.check_python()

    def test_the_whisper_model_is_asked_for_at_one_commit(self):
        def hub(repository, revision, allow_patterns, local_files_only=False):
            seen.append((repository, revision, local_files_only))
            if local_files_only:
                raise OSError("not here")
            return "/models/whisper"
        seen = []
        with patch.dict(sys.modules, {"huggingface_hub": SimpleNamespace(snapshot_download=hub)}):
            with self.assertRaisesRegex(SystemExit, "Whisper"):
                worker.whisper_folder(request())
            self.assertEqual([(*worker.WHISPER, True)], seen)
            self.assertEqual("/models/whisper", worker.whisper_folder(request(allowDownloads=True)))
        self.assertEqual((*worker.WHISPER, False), seen[-1])

    def chinese(self, files):
        """The list of files for Chinese with these contents, and a server that gives them."""
        listed = tuple((name, "https://example.invalid/" + name, hashlib.sha256(data).hexdigest(), len(data)) for name, data in files.items())
        for item in (patch.object(worker, "CHINESE", listed),
                     patch("urllib.request.urlopen", side_effect=lambda url, timeout: io.BytesIO(files[url.rsplit("/", 1)[1]]))):
            self.server = item.start()
            self.addCleanup(item.stop)

    def words(self):
        data = io.BytesIO()
        with zipfile.ZipFile(data, "w") as archive:
            archive.writestr("weights.npz", "words")
        return data.getvalue()

    def test_the_chinese_files_are_fetched_once_and_only_when_allowed(self):
        self.chinese({"Cangjie5_TC.json": b"[]", "spacy_ontonotes.zip": self.words()})
        with self.assertRaisesRegex(SystemExit, "allowDownloads"):
            worker.chinese_folder(request())
        self.server.assert_not_called()
        folder = worker.chinese_folder(request(allowDownloads=True))
        self.assertEqual("words", (folder / "spacy_ontonotes" / "weights.npz").read_text())
        self.assertEqual({"Cangjie5_TC.json", "spacy_ontonotes.zip", "spacy_ontonotes"}, {item.name for item in folder.iterdir()})
        self.assertEqual(folder, worker.chinese_folder(request()))
        self.assertEqual(2, self.server.call_count)

    def test_another_or_a_longer_chinese_file_is_not_kept(self):
        for wrong in (b"[}", b"[]" + b" " * 200000, b"["):
            files = {"Cangjie5_TC.json": b"[]"}
            self.chinese(files)
            files["Cangjie5_TC.json"] = wrong
            with self.assertRaisesRegex(SystemExit, "not the file"):
                worker.chinese_folder(request(allowDownloads=True))
            self.assertEqual([], list((self.data / "chinese").iterdir()))

    def test_only_chinese_text_makes_the_part_that_downloads(self):
        made = []
        class Converter:
            def __init__(self, model_dir=None):
                made.append(module.hf_hub_download(repo_id="x"))
            def __call__(self, text):
                return text + "!"
        module = SimpleNamespace(ChineseCangjieConverter=Converter, hf_hub_download=None)
        config = SimpleNamespace(pkuseg_home="~/.pkuseg")
        with patch.dict(sys.modules, {"spacy_pkuseg": SimpleNamespace(), "spacy_pkuseg.config": SimpleNamespace(config=config)}):
            worker.keep_chinese_for_chinese(module)
            worker.keep_chinese_for_chinese(module)   # a kept worker comes here for every request
            converter = module.ChineseCangjieConverter("/models")
            self.assertEqual([], made)
            module.ChineseCangjieConverter.folder = self.data
            self.assertEqual("a!", converter("a"))
            self.assertEqual("b!", converter("b"))
        self.assertEqual([str(self.data / "Cangjie5_TC.json")], made)
        self.assertEqual(str(self.data), config.pkuseg_home)

    def test_chatterbox_gets_a_setuptools_that_still_has_what_its_watermark_reads(self):
        listed = re.search(r"^setuptools==(\d+)", (worker.REQUIREMENTS / "chatterbox.txt").read_text(encoding="utf-8"), re.MULTILINE)
        self.assertLess(int(listed.group(1)), 82)   # 82 dropped pkg_resources, and resemble-perth then has no watermarker


if __name__ == "__main__":
    unittest.main()
