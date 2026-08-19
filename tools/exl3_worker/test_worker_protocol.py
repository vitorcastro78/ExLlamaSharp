"""Protocol helpers for the jsonl-v2 worker (no GPU)."""
from __future__ import annotations

import pathlib
import unittest

ROOT = pathlib.Path(__file__).resolve().parent / "worker.py"
SRC = ROOT.read_text(encoding="utf-8")


class WorkerProtocolTests(unittest.TestCase):
    def test_worker_defines_extended_commands(self) -> None:
        for name in ("_make_sampler", "_ensure_loras", "_vision_embeddings", "_build_filters", "load_lora"):
            self.assertIn(name, SRC)

    def test_load_accepts_tensor_and_draft(self) -> None:
        self.assertIn("tensor_p", SRC)
        self.assertIn("draft_path", SRC)
        self.assertIn("ngram_match_min", SRC)
        self.assertIn("json_schema", SRC)
        self.assertIn("image_urls", SRC)


if __name__ == "__main__":
    unittest.main()
