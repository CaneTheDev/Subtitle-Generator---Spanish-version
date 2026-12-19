# CELL 1: Verify T4 GPUs, Load HF_TOKEN, Setup llama-server (CUDA), & Download Qwen4-35B-A3B
# ---------------------------------------------------------------------------------------------

import os
os.environ["PYTHONUNBUFFERED"] = "1"
os.environ["HF_HUB_DISABLE_XET"] = "1"

# ▼▼▼ PASTE YOUR HUGGING FACE TOKEN HERE (from https://huggingface.co/settings/tokens) ▼▼▼
HF_TOKEN = ""  # e.g. "hf_xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"
# ▲▲▲ Leave blank if using Kaggle Add-ons > Secrets (HF_TOKEN) ▲▲▲

if HF_TOKEN.strip():
    os.environ["HF_TOKEN"] = HF_TOKEN.strip()
else:
    try:
        from kaggle_secrets import UserSecretsClient
        secret_tok = UserSecretsClient().get_secret("HF_TOKEN")
        if secret_tok:
            os.environ["HF_TOKEN"] = secret_tok.strip()
    except Exception:
        pass

import sys
import shutil
import tarfile
import logging
import subprocess
from pathlib import Path

# 0) Fail fast if Kaggle Accelerator is still set to None (CPU)
gpu_check = subprocess.run(["nvidia-smi", "-L"], capture_output=True, text=True)
if gpu_check.returncode != 0 or "T4" not in gpu_check.stdout:
    raise RuntimeError(
        "No NVIDIA Tesla T4 GPU detected!\n"
        "In Kaggle's right sidebar, set Settings > Accelerator > GPU T4 x2 (and Internet > ON), "
        "wait for the session to restart, then run Cell 1 again.\n"
        f"nvidia-smi output: {gpu_check.stdout} {gpu_check.stderr}"
    )

# Clean up old cached models to maximize disk space (~31.5 GB needed)
hf_hub_cache = Path("/root/.cache/huggingface/hub")
if hf_hub_cache.exists():
    for old_model in hf_hub_cache.glob("models--*"):
        shutil.rmtree(old_model, ignore_errors=True)

import requests
import huggingface_hub.constants
huggingface_hub.constants.HF_HUB_DISABLE_XET = True
from huggingface_hub import HfApi, snapshot_download

INPUT_DIR = "/kaggle/input/spanish-subtitles"
OUTPUT_DIR = "/kaggle/working/output"
BIN_DIR = "/tmp/llama_bin"
MODEL_DIR = "/tmp/qwen4_model"

Path(OUTPUT_DIR).mkdir(parents=True, exist_ok=True)
Path(BIN_DIR).mkdir(parents=True, exist_ok=True)

logging.basicConfig(
    level=logging.INFO,
    format="%(asctime)s - %(levelname)s - %(message)s",
    handlers=[
        logging.FileHandler(f"{OUTPUT_DIR}/setup.log", mode="w"),
        logging.StreamHandler(sys.stdout),
    ],
    force=True,
)
logger = logging.getLogger(__name__)


def find_srt_files():
    root = Path(INPUT_DIR)
    if not root.exists():
        candidates = [p for p in Path("/kaggle/input").iterdir() if p.is_dir()] if Path("/kaggle/input").exists() else []
        for c in candidates:
            srts = sorted(p for p in c.rglob("*.srt") if not p.name.lower().endswith(".en.srt"))
            if srts:
                return srts, c
        return [], root
    return sorted(p for p in root.rglob("*.srt") if not p.name.lower().endswith(".en.srt")), root


def flatten_binaries(extract_dir: Path, target_dir: Path):
    """Move llama-server and all .so* files into a single flat folder so LD_LIBRARY_PATH always finds them."""
    for p in extract_dir.rglob("*"):
        if p.is_file() or p.is_symlink():
            if p.name == "llama-server" or ".so" in p.name:
                dest = target_dir / p.name
                if dest.exists() or dest.is_symlink():
                    dest.unlink()
                shutil.move(str(p), str(dest))


def test_llama_server(srv_path: str) -> bool:
    env = os.environ.copy()
    env["LD_LIBRARY_PATH"] = f"{Path(srv_path).parent}:{env.get('LD_LIBRARY_PATH', '')}"
    test = subprocess.run([srv_path, "--list-devices"], env=env, capture_output=True, text=True)
    combined = (test.stdout or "") + "\n" + (test.stderr or "")
    if test.returncode == 0 and ("T4" in combined or "CUDA" in combined):
        logger.info("✓ llama-server CUDA devices verified:\n" + combined.strip())
        return True
    logger.warning(f"Binary CUDA check failed (code {test.returncode}): {combined.strip()}")
    return False


def setup_llama_server() -> str:
    srv = str(Path(BIN_DIR) / "llama-server")
    if Path(srv).exists() and test_llama_server(srv):
        return srv

    logger.info("Checking ggml-org/llama.cpp releases for prebuilt Ubuntu CUDA binary...")
    try:
        releases = requests.get("https://api.github.com/repos/ggml-org/llama.cpp/releases?per_page=10", timeout=30).json()
        if isinstance(releases, list):
            for rel in releases:
                assets = rel.get("assets", [])
                llama_tar = [a for a in assets if a["name"].startswith("llama-") and "bin-ubuntu-cuda-" in a["name"] and a["name"].endswith("-x64.tar.gz")]
                cudart_tar = [a for a in assets if a["name"].startswith("cudart-llama-") and "bin-ubuntu-cuda-" in a["name"] and a["name"].endswith("-x64.tar.gz")]

                if llama_tar:
                    tmp_extract = Path("/tmp/llama_extract")
                    shutil.rmtree(tmp_extract, ignore_errors=True)
                    tmp_extract.mkdir(parents=True, exist_ok=True)

                    for asset in (llama_tar[:1] + cudart_tar[:1]):
                        tgz_path = tmp_extract / asset["name"]
                        logger.info(f"Downloading {asset['name']}...")
                        with requests.get(asset["browser_download_url"], stream=True, timeout=120) as r:
                            r.raise_for_status()
                            with open(tgz_path, "wb") as f:
                                shutil.copyfileobj(r.raw, f)
                        with tarfile.open(tgz_path, "r:gz") as tar:
                            tar.extractall(tmp_extract)
                        tgz_path.unlink(missing_ok=True)

                    flatten_binaries(tmp_extract, Path(BIN_DIR))
                    shutil.rmtree(tmp_extract, ignore_errors=True)
                    break
    except Exception as e:
        logger.warning(f"Prebuilt download check failed: {e}")

    if Path(srv).exists():
        os.chmod(srv, 0o755)
        if test_llama_server(srv):
            return srv

    # Fallback: compile ONLY llama-server for Tesla T4 (sm_75)
    logger.info("Building llama-server natively for Kaggle Tesla T4 (sm_75)...")
    src_dir = "/tmp/llama_src"
    bld_dir = "/tmp/llama_build"
    shutil.rmtree(src_dir, ignore_errors=True)
    shutil.rmtree(bld_dir, ignore_errors=True)

    env = os.environ.copy()
    env["PATH"] = f"/usr/local/cuda/bin:{env.get('PATH', '')}"

    subprocess.run(["git", "clone", "--depth", "1", "https://github.com/ggml-org/llama.cpp.git", src_dir], check=True)
    subprocess.run([
        "cmake", "-S", src_dir, "-B", bld_dir,
        "-DGGML_CUDA=ON",
        "-DCMAKE_CUDA_ARCHITECTURES=75",
        "-DCMAKE_BUILD_TYPE=Release",
        "-DLLAMA_BUILD_TESTS=OFF",
        "-DLLAMA_BUILD_EXAMPLES=OFF",
        "-DLLAMA_CURL=OFF",
    ], env=env, check=True)
    subprocess.run(["cmake", "--build", bld_dir, "--target", "llama-server", "-j", "4"], env=env, check=True)

    flatten_binaries(Path(bld_dir) / "bin", Path(BIN_DIR))
    os.chmod(srv, 0o755)
    shutil.rmtree(src_dir, ignore_errors=True)
    shutil.rmtree(bld_dir, ignore_errors=True)

    if not test_llama_server(srv):
        raise RuntimeError("Built llama-server failed CUDA check.")
    return srv


def setup_qwen4_model() -> str:
    # 1) If you ever attach Qwen4 UD-IQ4_XS natively as a private Kaggle Dataset/Model, load it in 0s
    local_ggufs = sorted(Path("/kaggle/input").rglob("*UD-IQ4_XS*.gguf")) if Path("/kaggle/input").exists() else []
    if local_ggufs:
        Path(MODEL_DIR).mkdir(parents=True, exist_ok=True)
        for g in local_ggufs:
            link_path = Path(MODEL_DIR) / g.name
            if not link_path.exists():
                os.symlink(g, link_path)
        first_shard = [g for g in local_ggufs if "00001-of-" in g.name]
        chosen = str(first_shard[0] if first_shard else local_ggufs[0])
        logger.info(f"✓ Found Qwen4 natively in /kaggle/input: {chosen}")
        return chosen

    # 2) Otherwise download via Hugging Face (authenticated if HF_TOKEN is set)
    active_token = os.environ.get("HF_TOKEN") or None
    logger.info(f"HF authentication: {'ENABLED (faster speeds)' if active_token else 'OFF (unauthenticated)'}")

    repo_id = "unsloth/Qwen4-35B-A3B-GGUF"
    logger.info(f"Locating UD-IQ4_XS GGUF in {repo_id}...")
    files = HfApi(token=active_token).list_repo_files(repo_id)
    iq4_files = [f for f in files if "UD-IQ4_XS" in f and f.endswith(".gguf") and "mmproj" not in f.lower()]
    if not iq4_files:
        raise FileNotFoundError("Could not find UD-IQ4_XS GGUF files.")

    logger.info(f"Downloading {len(iq4_files)} model file(s) directly to {MODEL_DIR} (~32.0 GB)...")
    snapshot_download(
        repo_id=repo_id,
        allow_patterns=iq4_files,
        local_dir=MODEL_DIR,
        token=active_token,
    )

    ggufs = sorted(Path(MODEL_DIR).rglob("*.gguf"))
    first_shard = [g for g in ggufs if "00001-of-" in g.name]
    chosen = str(first_shard[0] if first_shard else ggufs[0])
    logger.info(f"✓ Qwen4-35B-A3B ready: {chosen}")
    return chosen


if __name__ == "__main__":
    logger.info("=" * 60)
    logger.info("CELL 1: Counting Subtitles & Preparing Qwen4-35B-A3B")
    logger.info("=" * 60)
    logger.info("Detected GPUs:\n" + gpu_check.stdout.strip())

    srt_files, resolved_dir = find_srt_files()
    logger.info(f"Dataset folder: {resolved_dir}")
    logger.info(f"Found {len(srt_files)} Spanish .srt subtitle file(s):")
    for idx, p in enumerate(srt_files, 1):
        logger.info(f"  {idx}. {p.name}")

    if not srt_files:
        logger.warning("No .srt files found! Make sure you attached 'spanish-subtitles' via + Add Input.")
    else:
        server_path = setup_llama_server()
        model_path = setup_qwen4_model()
        logger.info("=" * 60)
        logger.info("✓ CELL 1 COMPLETE — Run Cell 2 to translate all subtitles!")
        logger.info("=" * 60)










# CELL 2: Holistic Parallel Qwen4-35B-A3B Translation (--parallel 2)
# ------------------------------------------------------------------

import os
os.environ["PYTHONUNBUFFERED"] = "1"

import re
import time
import zipfile
import logging
import threading
import requests
import subprocess
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor, as_completed

INPUT_DIR = "/kaggle/input/spanish-subtitles"
OUTPUT_DIR = "/kaggle/working/output"
BIN_DIR = "/tmp/llama_bin"
MODEL_DIR = "/tmp/qwen4_model"

# True  -> "Episode 1.en.srt" (VLC auto-loads AND labels track as English)
# False -> "Episode 1.srt"    (Exact filename match for all TVs/players)
USE_EN_SUFFIX = True

# Optional: 1 sentence describing the show/characters for sharper context & names
SHOW_CONTEXT = ""  # e.g. "Show: Mexican drama 'La fuerza del destino' (characters: Iván, Lucrecia, Juan Jaime, Maripaz, Saúl, Doña Carlota)."

# Words that are identical in Spanish and English (should never trigger retry)
UNIVERSAL_WORDS = {
    "no", "oh", "ah", "eh", "ha", "uh", "um", "hm", "hmm", "ok", "okay",
    "wow", "hey", "shh", "mm", "mmm", "ay", "oy", "ja", "hi", "bye"
}

Path(OUTPUT_DIR).mkdir(parents=True, exist_ok=True)

logging.basicConfig(
    level=logging.INFO,
    format="%(asctime)s - %(levelname)s - %(message)s",
    handlers=[
        logging.FileHandler(f"{OUTPUT_DIR}/translation.log", mode="w"),
        logging.StreamHandler(),
    ],
    force=True,
)
logger = logging.getLogger(__name__)
_thread_local = threading.local()


def get_session() -> requests.Session:
    if not hasattr(_thread_local, "session"):
        _thread_local.session = requests.Session()
    return _thread_local.session


def fmt_elapsed(seconds: float) -> str:
    seconds = max(0.0, seconds)
    if seconds < 60:
        return f"{seconds:.1f}s"
    mins, secs = divmod(int(round(seconds)), 60)
    hours, mins = divmod(mins, 60)
    if hours > 0:
        return f"{hours}h {mins:02d}m {secs:02d}s"
    return f"{mins}m {secs:02d}s"


def find_srt_files():
    root = Path(INPUT_DIR)
    if not root.exists():
        candidates = [p for p in Path("/kaggle/input").iterdir() if p.is_dir()] if Path("/kaggle/input").exists() else []
        for c in candidates:
            srts = sorted(p for p in c.rglob("*.srt") if not p.name.lower().endswith(".en.srt"))
            if srts:
                return srts
        return []
    return sorted(p for p in root.rglob("*.srt") if not p.name.lower().endswith(".en.srt"))


def parse_srt(path: Path):
    content = path.read_text(encoding="utf-8-sig").strip()
    blocks = re.split(r"\r?\n\r?\n", content)
    cues = []
    for block in blocks:
        lines = block.splitlines()
        if len(lines) >= 3:
            cues.append((
                lines[0].strip(),
                lines[1].strip(),
                " ".join(line.strip() for line in lines[2:] if line.strip()),
            ))
    return cues


def call_qwen4(messages, max_tokens=2048):
    payload = {
        "messages": messages,
        "temperature": 0.3,
        "top_p": 0.85,
        "top_k": 20,
        "presence_penalty": 0.2,
        "max_tokens": max_tokens,
        "chat_template_kwargs": {"enable_thinking": False},
    }
    session = get_session()
    last_err = None
    for attempt in range(2):
        try:
            r = session.post("http://127.0.0.1:8080/v1/chat/completions", json=payload, timeout=240)
            r.raise_for_status()
            msg = r.json()["choices"][0]["message"]["content"] or ""
            msg = re.sub(r"<think>.*?</think>", "", msg, flags=re.DOTALL)
            if "</think>" in msg:
                msg = msg.split("</think>")[-1]
            return msg.strip()
        except Exception as e:
            last_err = e
            if attempt == 0:
                time.sleep(1.5)
    raise last_err


def parse_numbered_output(output: str, expected_ids: set[str]) -> dict[str, str]:
    parsed = dict(re.findall(r"^\s*\[(\d+)\]\s*(.+)", output, flags=re.MULTILINE))
    if len(parsed) < len(expected_ids):
        for m_id, m_text in re.findall(r"^\s*(\d+)[:.)]\s+(.+)", output, flags=re.MULTILINE):
            if m_id in expected_ids and m_id not in parsed:
                parsed[m_id] = m_text
    return parsed


def is_universal_line(text: str) -> bool:
    """True if every word is identical in English/Spanish (e.g., 'No, no, no.' or 'Oh, oh, oh.')."""
    words = re.findall(r"[a-záéíóúüñ]+", text.lower())
    return bool(words) and all(w in UNIVERSAL_WORDS for w in words)


def looks_like_chatter(text: str, orig_text: str) -> bool:
    """Reject LLM meta-commentary so essays can never leak into .srt files."""
    low = text.lower()
    bad_phrases = (
        "the user provided",
        "already in english",
        "already english",
        "same in both languages",
        "here's the translation",
        "here is the translation",
        "could you share",
        "more context",
        "**output:**",
        "translation is direct",
    )
    if any(p in low for p in bad_phrases):
        return True
    if "\n\n" in text:
        return True
    if len(text) > max(160, len(orig_text) * 4):
        return True
    return False


def translate_batch(cues_batch, prev_tail=None):
    context_block = ""
    if prev_tail:
        prev_lines = "\n".join(f"- {t}" for _, _, t in prev_tail[-3:])
        context_block = f"Previous dialogue context (do NOT translate/include these):\n{prev_lines}\n\n"

    numbered = "\n".join(f"[{idx}] {text}" for idx, _, text in cues_batch)
    expected_ids = {idx for idx, _, _ in cues_batch}

    system_msg = (
        "You are an expert Spanish-to-English TV subtitle translator.\n"
        "IMPORTANT FREEDOM: These Spanish subtitles were generated by automatic speech-to-text (Whisper) "
        "and may contain misheard words, homophone typos, or broken transcription phrasing. "
        "Whenever a line doesn't quite make sense literally, you have FULL FREEDOM to use the surrounding "
        "dialogue context to infer what the speaker actually meant and translate the true intended meaning "
        "into natural, idiomatic spoken English.\n\n"
        "RULES:\n"
        "1. Keep the EXACT [ID] prefix at the start of every line—never merge, skip, or reorder lines.\n"
        "2. Translate ALL Spanish dialogue, including short exclamations ('¿Qué?' -> 'What?', '¡Sí!' -> 'Yes!').\n"
        "3. Keep character names and universal exclamations ('No, no, no', 'Oh, oh') unchanged.\n"
        "4. Output ONLY the translated numbered lines, nothing else."
    )
    if SHOW_CONTEXT:
        system_msg += f"\n\n{SHOW_CONTEXT}"

    user_msg = f"{context_block}Translate these Spanish subtitle lines:\n{numbered}"
    output = call_qwen4([
        {"role": "system", "content": system_msg},
        {"role": "user", "content": user_msg},
    ])

    parsed = parse_numbered_output(output, expected_ids)

    to_retry = [
        item for item in cues_batch
        if item[0] not in parsed
        or (
            item[2].strip().lower() == parsed[item[0]].strip().lower()
            and len(item[2].split()) >= 3
            and not is_universal_line(item[2])
        )
    ]

    if to_retry:
        logger.warning(f"  ↻ Retrying {len(to_retry)}/{len(cues_batch)} missed/echoed line(s)...")
        for m_idx, _, m_text in to_retry:
            single_raw = call_qwen4([
                {
                    "role": "system",
                    "content": (
                        "You are a silent Spanish-to-English subtitle translator. "
                        "Reply with ONLY: [ID] <English translation>. "
                        "NEVER explain, comment, or ask questions. If the line is already valid English "
                        "or a name/interjection, repeat it unchanged after [ID]."
                    ),
                },
                {"role": "user", "content": f"[{m_idx}] {m_text}"},
            ], max_tokens=120)

            single_parsed = parse_numbered_output(single_raw, {m_idx})
            candidate = single_parsed.get(m_idx, single_raw).strip().strip('"').strip()

            if candidate and not looks_like_chatter(candidate, m_text):
                parsed[m_idx] = candidate

    return [(idx, ts, parsed.get(idx, orig)) for idx, ts, orig in cues_batch]


def translate_all():
    session_t0 = time.time()
    srt_files = find_srt_files()
    logger.info("=" * 60)
    logger.info(f"CELL 2: Qwen4-35B-A3B Holistic Parallel Translation ({len(srt_files)} file(s))")
    logger.info("=" * 60)

    if not srt_files:
        logger.warning("No .srt files found in /kaggle/input/spanish-subtitles!")
        return

    servers = list(Path(BIN_DIR).rglob("llama-server"))
    ggufs = sorted(Path(MODEL_DIR).rglob("*.gguf"))
    if not servers or not ggufs:
        raise RuntimeError("Missing llama-server or Qwen4 model. Run Cell 1 first!")

    server_bin = str(servers[0])
    first_shard = [g for g in ggufs if "00001-of-" in g.name]
    model_path = str(first_shard[0] if first_shard else ggufs[0])

    env = os.environ.copy()
    env["LD_LIBRARY_PATH"] = f"{Path(server_bin).parent}:{env.get('LD_LIBRARY_PATH', '')}"

    cmd = [
        server_bin,
        "-m", model_path,
        "-ngl", "99",
        "--tensor-split", "0.5,0.5",
        "-ot", "per_layer_token_embd=CPU",
        "-fa", "on",
        "-c", "6144",
        "--parallel", "2",
        "--reasoning", "off",
        "--spec-type", "draft-mtp",
        "--spec-draft-n-max", "2",
        "--host", "127.0.0.1",
        "--port", "8080",
    ]

    load_t0 = time.time()
    logger.info("Starting Qwen4-35B-A3B server (--parallel 2)...")
    server_log = open(f"{OUTPUT_DIR}/llama_server.log", "w")
    proc = subprocess.Popen(cmd, env=env, stdout=server_log, stderr=subprocess.STDOUT)

    try:
        ready = False
        for _ in range(120):
            if proc.poll() is not None:
                raise RuntimeError(f"llama-server exited early! Check {OUTPUT_DIR}/llama_server.log")
            try:
                if requests.get("http://127.0.0.1:8080/health", timeout=2).status_code == 200:
                    ready = True
                    break
            except Exception:
                pass
            time.sleep(2)

        if not ready:
            raise TimeoutError("Timed out waiting for Qwen4 server.")

        logger.info(f"✓ Qwen4-35B-A3B (--parallel 2) online in {fmt_elapsed(time.time() - load_t0)}! Starting translation...")

        translate_t0 = time.time()
        processed_count = 0
        total_files = len(srt_files)

        for idx, srt_path in enumerate(srt_files, 1):
            out_name = f"{srt_path.stem}.en.srt" if USE_EN_SUFFIX else srt_path.name
            out_path = Path(OUTPUT_DIR) / out_name

            if out_path.exists():
                logger.info(f"[{idx}/{total_files}] ⏭ Skipped (already exists): {out_name}")
                continue

            cues = parse_srt(srt_path)
            logger.info(f"\n[{idx}/{total_files}] Translating: {srt_path.name} ({len(cues)} cues) → {out_name}")
            t0 = time.time()

            batch_size = 45
            batches = []
            for b_idx, i in enumerate(range(0, len(cues), batch_size)):
                prev_tail = cues[max(0, i - 3):i] if i > 0 else None
                batches.append((b_idx, cues[i:i + batch_size], prev_tail))

            results = [None] * len(batches)
            completed = 0

            def run_one(b_idx, batch, prev_tail):
                tb = time.time()
                out = translate_batch(batch, prev_tail)
                return b_idx, out, time.time() - tb

            with ThreadPoolExecutor(max_workers=2) as pool:
                futures = [
                    pool.submit(run_one, b_idx, batch, prev_tail)
                    for b_idx, batch, prev_tail in batches
                ]
                for fut in as_completed(futures):
                    b_idx, out, dt = fut.result()
                    results[b_idx] = out
                    completed += 1
                    elapsed = time.time() - t0
                    eta_sec = (elapsed / completed) * (len(batches) - completed)
                    logger.info(
                        f"  Batch {b_idx + 1}/{len(batches)} done in {dt:.1f}s "
                        f"| Elapsed: {fmt_elapsed(elapsed)} | ETA: {fmt_elapsed(eta_sec)}"
                    )

            translated = [cue for part in results for cue in part]

            with open(out_path, "w", encoding="utf-8") as f:
                for cue_id, ts, text in translated:
                    f.write(f"{cue_id}\n{ts}\n{text.strip()}\n\n")

            processed_count += 1
            file_time = time.time() - t0
            remaining_files = total_files - idx
            if remaining_files > 0 and processed_count > 0:
                avg_file = (time.time() - translate_t0) / processed_count
                season_eta = fmt_elapsed(avg_file * remaining_files)
                logger.info(f"✓ Saved {out_path.name} — Time used: {fmt_elapsed(file_time)} | Season ETA: ~{season_eta}")
            else:
                logger.info(f"✓ Saved {out_path.name} — Time used: {fmt_elapsed(file_time)}")

        zip_path = Path("/kaggle/working/english_subtitles.zip")
        with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as zf:
            for srt_out in sorted(Path(OUTPUT_DIR).glob("*.srt")):
                zf.write(srt_out, arcname=srt_out.name)

        logger.info("=" * 60)
        logger.info(f"✓ ALL DONE! Total time used: {fmt_elapsed(time.time() - session_t0)}")
        logger.info(f"Download from: {OUTPUT_DIR} or {zip_path}")
        logger.info("=" * 60)

    finally:
        proc.terminate()
        try:
            proc.wait(timeout=5)
        except Exception:
            proc.kill()
        server_log.close()


if __name__ == "__main__":
    translate_all()