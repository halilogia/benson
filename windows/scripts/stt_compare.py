"""Records Turkish commands in your own voice and compares local speech models on them.

    python windows/scripts/stt_compare.py              record, then compare
    python windows/scripts/stt_compare.py --compare    compare existing recordings only
    python windows/scripts/stt_compare.py --download   only fetch the models

Needs: sherpa_onnx, numpy, sounddevice. Recordings, models and the report stay in .local/stt-bench/
(git-ignored); audio never leaves this computer.
"""
import argparse
import hashlib
import os
import re
import sys
import threading
import time
import urllib.request
import wave
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[2] / ".local" / "stt-bench"
RATE = 16000
PHRASES = [
    "youtube aç",
    "twitter'a gir profilimi aç",
    "chrome'u kapat",
    "sesi kıs",
    "sesi kapat",
    "müziği duraklat",
    "sıradaki şarkıya geç",
    "not defterini aç",
    "hesap makinesini aç",
    "şunu hatırla toplantı salı günü",
    "spotify'ı aç ve çalma listemi başlat",
    "gmail'deki son maili oku",
    "github'da benson projesini aç",
    "ekrandaki hatayı bana açıkla",
    "yarın sabah dokuza hatırlatıcı kur",
]

HF = "https://huggingface.co/{repo}/resolve/{rev}/{file}"
SEDA_LM = {
    "lm/2gram.fst": "4adb924afc6d58baef5ab6e51ed4a3c574b6d3797398d2887e8e0bf605e91678",
    "lm/rnnlm.int8.onnx": "5c398a430e96400235e14cee6b2dfb2b39869ba733035b869d81f51a15289678",
    "tokens.txt": None,
}
# Pinned revision + SHA-256 (None: small text file without a published hash).
DOWNLOADS = {
    "whisper-small": ("csukuangfj/sherpa-onnx-whisper-small", "8f3c18b358db4d1f2fc1eae49d75cd20989e4309", {
        "small-encoder.int8.onnx": "4cbe7b22fa9026b843b60a68640c747de05bafb1a11b57edc0e66c232d9f33a9",
        "small-decoder.int8.onnx": "acad50b5c782696e91b55914cc5ab4f756f1532f76e22aa6fc615f39fb69a8ee",
        "small-tokens.txt": None,
    }),
    "seda-v0.2-tiny": ("atasoglu/seda-v0.2-tiny", "4004cc19758ef5ec8f756d066dfd360b4635e90c", {
        "encoder.int8.onnx": "009f0e2e74497a99600a4f4d58bad67efe85ebd3105aae03d73ee7e515a49df2",
        "decoder.onnx": "5e30aa55ec9a83b7ca8fa830cee654b1336d3b67ac32ec4219c260204b7ab7ad",
        "joiner.int8.onnx": "fff218a9176204908377193313caf01496dd673022cb79347deeb0a195ad8633",
        **SEDA_LM,
    }),
    "seda-v0.2": ("atasoglu/seda-v0.2", "032365c4fbe10411e3ae367b5f2e8eabb0711a82", {
        "encoder.int8.onnx": "cae04ec40a7505a30c1cf1388b473023e8c8cc31201a34b6fee483383d675809",
        "decoder.onnx": "d108635fa0d598ddfc62dfdbb052ce88b7a6622f1d03e09b02554a26d6872e91",
        "joiner.int8.onnx": "ed933990d058f3d1b8e2263459e87d4153e6eb74b8d4a55f26074065e67a6717",
        **SEDA_LM,
    }),
}


def download_models():
    for name, (repo, rev, files) in DOWNLOADS.items():
        for file, sha in files.items():
            dest = ROOT / "models" / name / file
            if dest.exists():
                continue
            print(f"İndiriliyor: {name}/{file}", flush=True)
            dest.parent.mkdir(parents=True, exist_ok=True)
            part = dest.with_name(dest.name + ".part")
            digest = hashlib.sha256()
            req = urllib.request.Request(HF.format(repo=repo, rev=rev, file=file), headers={"User-Agent": "stt-compare"})
            with urllib.request.urlopen(req, timeout=60) as src, open(part, "wb") as dst:
                while chunk := src.read(1 << 20):
                    digest.update(chunk)
                    dst.write(chunk)
            if sha and digest.hexdigest() != sha:
                part.unlink()
                raise SystemExit(f"SHA-256 uyuşmuyor: {name}/{file}")
            part.replace(dest)


# ---------- comparison ----------

def words(text):
    """Folds case, apostrophes and punctuation so only real recognition errors count."""
    text = text.replace("İ", "i").replace("I", "ı").lower().replace("\u0307", "")
    return re.sub(r"[^\w ]", " ", re.sub(r"['’]", "", text)).split()


def edits(ref, hyp):
    row = list(range(len(hyp) + 1))
    for i, a in enumerate(ref, 1):
        prev, row[0] = row[0], i
        for j, b in enumerate(hyp, 1):
            prev, row[j] = row[j], min(row[j] + 1, row[j - 1] + 1, prev + (a != b))
    return row[-1]


def whisper(folder, prefix):
    import sherpa_onnx
    rec = sherpa_onnx.OfflineRecognizer.from_whisper(
        encoder=str(folder / f"{prefix}-encoder.int8.onnx"), decoder=str(folder / f"{prefix}-decoder.int8.onnx"),
        tokens=str(folder / f"{prefix}-tokens.txt"), language="tr", task="transcribe", num_threads=4)

    def run(audio):
        s = rec.create_stream()
        s.accept_waveform(RATE, np.concatenate([audio, np.zeros(RATE // 10, np.float32)]))
        rec.decode_stream(s)
        return s.result.text.strip()
    return run


def seda(folder):
    """The model card's "balanced" mode: beam 4 with the language model."""
    import sherpa_onnx
    rec = sherpa_onnx.OnlineRecognizer.from_transducer(
        tokens=str(folder / "tokens.txt"), encoder=str(folder / "encoder.int8.onnx"),
        decoder=str(folder / "decoder.onnx"), joiner=str(folder / "joiner.int8.onnx"), num_threads=1,
        decoding_method="modified_beam_search", max_active_paths=4, lm=str(folder / "lm" / "rnnlm.int8.onnx"),
        lm_scale=0.6, lodr_fst=str(folder / "lm" / "2gram.fst"), lodr_scale=-0.5)

    def run(audio):
        s = rec.create_stream()
        # Trailing silence must outlast one 1.28 s chunk or the last word is dropped.
        s.accept_waveform(RATE, np.concatenate([audio, np.zeros(2 * RATE, np.float32)]))
        s.input_finished()
        while rec.is_ready(s):
            rec.decode_stream(s)
        return rec.get_result(s).strip()
    return run


def load_wav(path):
    with wave.open(str(path)) as w:
        if (w.getframerate(), w.getnchannels(), w.getsampwidth()) != (RATE, 1, 2):
            raise SystemExit(f"{path.name}: 16 kHz, tek kanal, 16 bit olmalı")
        return np.frombuffer(w.readframes(w.getnframes()), np.int16).astype(np.float32) / 32768


def compare(rec_dir):
    items = [(p, load_wav(f)) for i, p in enumerate(PHRASES) if (f := rec_dir / f"{i:02d}.wav").exists()]
    if not items:
        raise SystemExit("Kayıt bulunamadı.")
    download_models()
    models = ROOT / "models"
    base = Path(os.environ.get("LOCALAPPDATA", "")) / "Benson" / "Models" / "whisper-tr"
    engines = [("whisper-small", lambda: whisper(models / "whisper-small", "small")),
               ("seda-v0.2-tiny", lambda: seda(models / "seda-v0.2-tiny")),
               ("seda-v0.2", lambda: seda(models / "seda-v0.2"))]
    if (base / "base-encoder.int8.onnx").exists():
        engines.insert(0, ("whisper-base (şu anki)", lambda: whisper(base, "base")))

    summary, detail = [], []
    for name, load in engines:
        print(f"Deneniyor: {name}", flush=True)
        run = load()
        run(items[0][1])  # warm-up, not timed
        wrong = total = exact = 0
        times = []
        detail.append(f"\n## {name}\n")
        for phrase, audio in items:
            start = time.perf_counter()
            text = run(audio)
            times.append(time.perf_counter() - start)
            ref = words(phrase)
            e = edits(ref, words(text))
            wrong, total, exact = wrong + e, total + len(ref), exact + (e == 0)
            detail.append(f"- {'✓' if e == 0 else '✗'} {phrase} → {text or '(boş)'}")
        summary.append(f"| {name} | {exact}/{len(items)} | %{100 * wrong / total:.0f} | {np.median(times):.2f} sn |")
    report = "\n".join(["# Türkçe ses modeli karşılaştırması", "", f"{len(items)} kayıt: `{rec_dir}`", "",
                        "| Model | Tam doğru | Kelime hatası | Medyan süre |", "|---|---|---|---|", *summary, *detail, ""])
    (rec_dir / "rapor.md").write_text(report, encoding="utf-8")
    print(report)
    return report


# ---------- recorder ----------

class Recorder:
    def __init__(self, rec_dir):
        import tkinter as tk
        import sounddevice
        self.tk, self.sd, self.dir = tk, sounddevice, rec_dir
        self.index, self.stream, self.blocks = 0, None, []
        rec_dir.mkdir(parents=True, exist_ok=True)

        self.win = tk.Tk()
        self.win.title("Benson ses testi")
        self.win.geometry("640x400")
        self.count = tk.Label(self.win, font=("Segoe UI", 11))
        self.count.pack(pady=(18, 0))
        tk.Label(self.win, text="Bunu Benson'a söyler gibi oku:", font=("Segoe UI", 11)).pack(pady=(8, 0))
        self.phrase = tk.Label(self.win, font=("Segoe UI", 20, "bold"), wraplength=600)
        self.phrase.pack(pady=14)
        self.rec_btn = tk.Button(self.win, font=("Segoe UI", 14), width=22, command=self.toggle)
        self.rec_btn.pack(pady=6)
        row = tk.Frame(self.win)
        row.pack(pady=6)
        self.nav = [tk.Button(row, text=t, width=12, command=c) for t, c in
                    (("◀ Önceki", lambda: self.go(-1)), ("Dinle", self.play), ("Sonraki ▶", lambda: self.go(1)))]
        for b in self.nav:
            b.pack(side="left", padx=4)
        self.cmp_btn = tk.Button(self.win, text="Bitir ve karşılaştır", width=22, command=self.finish)
        self.cmp_btn.pack(pady=10)
        self.status = tk.Label(self.win, wraplength=600, text="Boşluk tuşu: kaydı başlat / durdur")
        self.status.pack()
        self.win.bind("<space>", self.on_space)
        self.win.protocol("WM_DELETE_WINDOW", self.close)
        self.show()

    def path(self):
        return self.dir / f"{self.index:02d}.wav"

    def show(self):
        done = sum((self.dir / f"{i:02d}.wav").exists() for i in range(len(PHRASES)))
        self.count["text"] = f"Cümle {self.index + 1}/{len(PHRASES)}   Kaydedilen: {done}"
        self.phrase["text"] = PHRASES[self.index]
        self.rec_btn["text"] = "■ Durdur" if self.stream else ("● Yeniden kaydet" if self.path().exists() else "● Kaydet")

    def on_space(self, _event):
        # Without focus moved away, a focused button would also react to the space bar.
        self.win.focus_set()
        self.toggle()
        return "break"

    def toggle(self):
        if str(self.rec_btn["state"]) == "disabled":
            return
        if self.stream:
            self.stop()
            return
        self.sd.stop()
        self.blocks = []
        try:
            self.stream = self.sd.InputStream(samplerate=RATE, channels=1, dtype="int16",
                                              callback=lambda data, *_: self.blocks.append(data.copy()))
            self.stream.start()
            self.status["text"] = "Kaydediliyor..."
        except Exception as ex:
            self.stream = None
            self.status["text"] = f"Mikrofon açılamadı: {ex}"
        self.show()

    def stop(self):
        self.stream.stop()
        self.stream.close()
        self.stream = None
        audio = np.concatenate(self.blocks) if self.blocks else np.zeros((0, 1), np.int16)
        peak = int(np.abs(audio.astype(np.int32)).max()) if len(audio) else 0
        if len(audio) < RATE // 2 or peak < 300:
            self.status["text"] = "Kayıt çok kısa ya da sessiz, kaydedilmedi. Tekrar dene."
        else:
            with wave.open(str(self.path()), "wb") as w:
                w.setnchannels(1)
                w.setsampwidth(2)
                w.setframerate(RATE)
                w.writeframes(audio.tobytes())
            self.status["text"] = "Kaydedildi."
            if self.index < len(PHRASES) - 1:
                self.index += 1
        self.show()

    def go(self, step):
        if not self.stream:
            self.index = max(0, min(len(PHRASES) - 1, self.index + step))
            self.show()

    def play(self):
        if not self.stream and self.path().exists():
            self.sd.play(load_wav(self.path()), RATE)

    def finish(self):
        if self.stream:
            self.stop()
        for b in (self.rec_btn, self.cmp_btn, *self.nav):
            b["state"] = "disabled"
        self.status["text"] = "Karşılaştırılıyor, bir dakika kadar sürebilir..."
        result = []

        def work():
            try:
                compare(self.dir)
                result.append(f"Bitti. Rapor: {self.dir / 'rapor.md'}")
            except (Exception, SystemExit) as ex:
                result.append(f"Hata: {ex}")

        def poll():
            if not result:
                self.win.after(300, poll)
                return
            self.status["text"] = result[0]
            for b in (self.rec_btn, self.cmp_btn, *self.nav):
                b["state"] = "normal"

        threading.Thread(target=work, daemon=True).start()
        poll()

    def close(self):
        if self.stream:
            self.stream.close()
        self.win.destroy()


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser(description="Türkçe ses modeli karşılaştırması")
    ap.add_argument("--compare", action="store_true", help="yalnız mevcut kayıtları karşılaştır")
    ap.add_argument("--download", action="store_true", help="yalnız modelleri indir")
    ap.add_argument("--dir", type=Path, default=ROOT / "kayitlar", help="kayıt klasörü")
    args = ap.parse_args()
    if args.download:
        download_models()
    elif args.compare:
        compare(args.dir)
    else:
        Recorder(args.dir).win.mainloop()


if __name__ == "__main__":
    main()
