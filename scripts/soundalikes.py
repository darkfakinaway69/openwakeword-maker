"""Finds what sounds like a wake word: phrases so close that they are better added to the wake word itself, and
everyday words and phrases that could wake it up by mistake, to put in "Don't wake up for".

1. Predicts: writes the phrase as sounds (the same espeak sounds the voices are given) and looks for common
   English words, alone or in a row, that sound close to it.
2. Tests, when a finished model of the phrase is given: made-up voices say the predicted phrases, and the model
   listens to them the way an app does. Without a model the lists stay a prediction.

Usage: soundalikes.py WORK_DIR "hey destroyer" OUT_DIR NOTES.md [--model hey_destroyer.tflite] [--also "gladys, hey glad"]
"""
import argparse
import os
import shutil
import sys
import unicodedata
import wave

import numpy as np

WORDS = 15000     # how many of the most common English words to look through
TESTED = 160      # predicted phrases the model is tested with...
VOICES = 6        # ...and how many voices say each of them
SHOWN = 20        # most phrases in the list
SUGGESTED = 8     # phrases in the ready-to-paste line (few, so each gets enough training clips)
CLIPS = 10        # phrases put in the download to listen to
TOO_CLOSE = 0.6   # phrases closer than this can't be told apart from the wake word: teaching it to ignore them would
                  # harm it, so they are suggested as other ways to say it
ALIKE = 10        # most of those in the list
WAYS = 5          # ways to say it in the ready-to-paste line, with the ones typed: they share the training clips

# --- how different two sounds are (0 = the same, about 1 = nothing alike) ---
# vowels: (how open the mouth is, how far back the tongue is, rounded lips), each 0..1
VOWELS = {"i": (0, 0, 0), "ɪ": (.2, .15, 0), "e": (.35, 0, 0), "ɛ": (.6, .1, 0), "æ": (.85, .1, 0), "a": (1, .3, 0),
          "ə": (.5, .5, 0), "ʌ": (.65, .6, 0), "ɑ": (1, .9, 0), "ɔ": (.65, 1, 1), "o": (.35, 1, 1), "ʊ": (.2, .85, .7),
          "u": (0, 1, 1)}
# consonants: (place from lips 0 to throat 1, kind, voiced)
CONSONANTS = {"p": (0, "stop", 0), "b": (0, "stop", 1), "t": (.4, "stop", 0), "d": (.4, "stop", 1),
              "k": (.8, "stop", 0), "ɡ": (.8, "stop", 1), "f": (.1, "hiss", 0), "v": (.1, "hiss", 1),
              "θ": (.25, "hiss", 0), "ð": (.25, "hiss", 1), "s": (.4, "hiss", 0), "z": (.4, "hiss", 1),
              "ʃ": (.55, "hiss", 0), "ʒ": (.55, "hiss", 1), "h": (1, "hiss", 0), "tʃ": (.5, "stop-hiss", 0),
              "dʒ": (.5, "stop-hiss", 1), "m": (0, "nose", 1), "n": (.4, "nose", 1), "ŋ": (.8, "nose", 1),
              "l": (.4, "glide", 1), "ɹ": (.55, "glide", 1), "j": (.65, "glide", 1), "w": (.1, "glide", 1)}
SAME = {"ɚ": "əɹ", "ɝ": "əɹ", "ɜ": "əɹ", "ᵻ": "ɪ", "ɐ": "ʌ", "ɾ": "d", "ʔ": "t", "g": "ɡ", "r": "ɹ", "ɫ": "l", "ɬ": "l",
        "x": "k", "ɒ": "ɑ", "y": "u", "ɹɹ": "ɹ"}
DIPHTHONGS = ["eɪ", "aɪ", "ɔɪ", "aʊ", "oʊ"]
SOUNDS = [""] + list(VOWELS) + DIPHTHONGS + list(CONSONANTS)   # "" fills up short words
NUMBER = {s: i for i, s in enumerate(SOUNDS)}


def leave_out(s):
    """What it costs when a sound is missing or extra."""
    return .5 if s in ("ə", "ɪ", "h") else .8 if s in VOWELS or s in DIPHTHONGS else 1.0


def swap(a, b):
    """What it costs when one sound is heard instead of another."""
    if a == b:
        return 0.0
    va, vb = a in VOWELS or a in DIPHTHONGS, b in VOWELS or b in DIPHTHONGS
    if va != vb:
        return 1.4
    if va:  # compare where the vowels start and where they end
        ends = [(np.array(VOWELS[a[i]]) - np.array(VOWELS[b[i]])) * (1, .7, .4) for i in (0, -1)]
        return min(1.0, .1 + .8 * float(np.mean([np.linalg.norm(e) for e in ends])))
    (pa, ka, xa), (pb, kb, xb) = CONSONANTS[a], CONSONANTS[b]
    kind = 0 if ka == kb else .3 if ka in kb or kb in ka else .55
    return min(1.2, .1 + .6 * abs(pa - pb) + kind + .2 * (xa != xb))


def sounds_of(text, say):
    """'Hey you' -> numbers of its sounds: h eɪ j u"""
    raw = "".join(p for sentence in say(text) for p in sentence)
    raw = "".join(c for c in unicodedata.normalize("NFD", raw) if not unicodedata.combining(c))
    for old, new in SAME.items():
        raw = raw.replace(old, new)
    out, i = [], 0
    while i < len(raw):
        size = 2 if raw[i:i + 2] in NUMBER else 1
        s = raw[i:i + size]
        if s in NUMBER:  # everything else is stress marks, lengths and spaces
            if not (out and s == "ɹ" and SOUNDS[out[-1]] == "ɹ"):
                out.append(NUMBER[s])
        i += size
    return out


def predict(target, words, table, lengths, commonness, swaps, skips):
    """Common words, alone or up to 4 in a row, that sound like target: {(words...): distance}."""
    n = len(target)
    longest = table.shape[1]
    top = [[] for _ in range(n)]   # per start: (end, word, distance)
    for start in range(n):
        # edit distance between every word and target[start:end], for all words at once
        ends = range(start, n + 1)
        row = np.array([sum(skips[target[start:e]]) for e in ends], dtype=np.float32)
        row = np.repeat(row[None], len(words), 0)
        final = np.where((lengths == 0)[:, None], row, np.inf)
        for k in range(longest):
            s = table[:, k]
            new = np.empty_like(row)
            new[:, 0] = row[:, 0] + skips[s]
            for j in range(1, len(ends)):
                t = target[start + j - 1]
                new[:, j] = np.minimum(np.minimum(row[:, j] + skips[s], new[:, j - 1] + skips[t]),
                                       row[:, j - 1] + swaps[s, t])
            row = new
            final = np.where((lengths == k + 1)[:, None], row, final)
        for j in range(1, len(ends)):
            rank = final[:, j] + commonness
            for w in np.argpartition(rank, 40)[:40]:
                if final[w, j] <= .5 * max(j, 2):
                    top[start].append((start + j, int(w), float(final[w, j]), float(rank[w])))

    # put words in a row until they cover the phrase; the start or the end may be missing (at a cost)
    beams = [[] for _ in range(n + 1)]
    for start in range(n):
        missing = float(sum(skips[target[:start]]))
        if start <= n * .4:
            beams[start].append((missing, missing, ()))
        beams[start] = sorted(beams[start])[:400]
        for rank, dist, said in beams[start]:
            if len(said) == 4:
                continue
            for end, w, d, r in top[start]:
                beams[end].append((rank + r, dist + d, said + (w,)))
    found = {}
    for end in range(n + 1):
        missing = float(sum(skips[target[end:]]))
        if n - end > n * .4:
            continue
        for rank, dist, said in sorted(beams[end])[:4000]:
            if said:
                text = " ".join(words[w] for w in said)
                old = found.get(text)
                if old is None or rank + missing < old[0]:
                    found[text] = (rank + missing, dist + missing)
    return found


def distance(a, b, swaps, skips):
    """How different two phrases sound, from start to end."""
    row = np.concatenate([[0], np.cumsum(skips[b])])
    for s in a:
        new = [row[0] + skips[s]]
        for j, t in enumerate(b, 1):
            new.append(min(row[j] + skips[s], new[-1] + skips[t], row[j - 1] + swaps[s, t]))
        row = new
    return float(row[-1])


def varied(ranked, count, most=3, free=()):
    """The first `count` phrases, without filling the list with the same word over and over (`free`: words that may)."""
    seen, out = {}, []
    for text in ranked:
        words = [w for w in text.split() if len(w) > 3 and w not in free] or [text]
        if all(seen.get(w, 0) < most for w in words):
            out.append(text)
            for w in words:
                seen[w] = seen.get(w, 0) + 1
            if len(out) == count:
                break
    return out


def make_clips(work, texts, folder, voices):
    """Every voice says every phrase: folder/<phrase number>_<voice number>.wav"""
    sys.path.insert(0, os.path.join(work, "piper-sample-generator"))
    from generate_samples import generate_samples
    # sorted by length, because the clips made together are all as long as the longest of them
    order = sorted(range(len(texts)), key=lambda i: len(texts[i]))
    jobs = [(i, v) for i in order for v in range(voices)]
    generate_samples(text=[texts[i] for i, _ in jobs], max_samples=len(jobs), batch_size=min(50, len(jobs)),
                     noise_scales=[1.0], noise_scale_ws=[1.0], length_scales=[.75, 1.0, 1.25], output_dir=folder,
                     auto_reduce_batch_size=True, file_names=[f"{i}_{v}.wav" for i, v in jobs])


class Listener:
    """Plays clips through a finished model like an app does (the same steps as check_audio.py)."""

    def __init__(self, work, model):
        import onnxruntime as ort
        from tflite_runtime.interpreter import Interpreter
        models = os.path.join(work, "openwakeword/openwakeword/resources/models")
        self.mel = ort.InferenceSession(os.path.join(models, "melspectrogram.onnx"), providers=["CPUExecutionProvider"])
        self.emb = ort.InferenceSession(os.path.join(models, "embedding_model.onnx"), providers=["CPUExecutionProvider"])
        self.wake = Interpreter(model_path=model)
        self.wake.allocate_tensors()
        self.input = self.wake.get_input_details()[0]
        self.output = self.wake.get_output_details()[0]["index"]

    def best_score(self, path):
        with wave.open(path, "rb") as f:   # Piper's clips are 16 kHz, 16 bit, mono
            audio = np.frombuffer(f.readframes(f.getnframes()), dtype=np.int16).astype(np.float32)
        # 2 s of quiet before (fills the model's history), at least 0.5 s after, in whole seconds
        size = -(-(32000 + len(audio) + 8000) // 16000) * 16000
        audio = np.pad(audio, (32000, size - 32000 - len(audio)))
        spec = np.squeeze(self.mel.run(None, {self.mel.get_inputs()[0].name: audio[None]})[0]) / 10 + 2
        windows = np.stack([spec[i:i + 76] for i in range(0, len(spec) - 75, 8)])[..., None].astype(np.float32)
        embeddings = self.emb.run(None, {self.emb.get_inputs()[0].name: windows})[0].reshape(-1, 96)
        frames, best = self.input["shape"][1], 0.0
        for j in range(frames, len(embeddings) + 1):
            self.wake.set_tensor(self.input["index"], embeddings[j - frames:j][None])
            self.wake.invoke()
            best = max(best, float(self.wake.get_tensor(self.output)[0, 0]))
        return best


def candidates(spellings, say):
    """Sound-alikes of all spellings, most likely first: (too close to tell apart, the others, and a function that says
    whether a phrase is too close to any of these)."""
    from pronouncing import phones_for_word
    from wordfreq import top_n_list, zipf_frequency
    words, sounds = [], []
    for w in top_n_list("en", WORDS):
        if w.isascii() and w.isalpha() and (len(w) > 2 or zipf_frequency(w, "en") > 5.5) and (len(w) > 1 or w in "ai"):
            s = sounds_of(w, say)
            # not in the pronunciation dictionary: mostly abbreviations and foreign words
            if s and len(s) <= 14 and any(c in "aeiouy" for c in w) and phones_for_word(w):
                words.append(w)
                sounds.append(s)
    lengths = np.array([len(s) for s in sounds])
    table = np.array([s + [0] * (lengths.max() - len(s)) for s in sounds])
    commonness = np.array([.2 * max(0, 6 - zipf_frequency(w, "en")) + .4 for w in words], dtype=np.float32)
    skips = np.array([0] + [leave_out(s) for s in SOUNDS[1:]], dtype=np.float32)
    swaps = np.array([[swap(a, b) if a and b else 0 for b in SOUNDS] for a in SOUNDS], dtype=np.float32)

    found, close = {}, set()
    targets = [t for t in (np.array(sounds_of(s, say), dtype=int) for s in spellings) if len(t)]
    for target in targets:
        for text, (rank, dist) in predict(target, words, table, lengths, commonness, swaps, skips).items():
            if dist < TOO_CLOSE:
                close.add(text)
            found[text] = min(found.get(text, 9e9), rank / len(target))
    ranked = [t for t in sorted(found, key=found.get) if not any(f" {s} " in f" {t} " for s in spellings)]
    # of phrases that sound the same (two, too), only the likeliest
    alike, out, how_far = {}, {}, {}
    same = {tuple(t) for t in targets}   # the voices would say these just like the wake word: nothing new to learn
    for t in [t for t in ranked if t in close][:1000]:
        s = tuple(sounds_of(t, say))   # in a row, words can sound different than alone
        far = min(distance(s, target, swaps, skips) for target in targets)
        if s and s not in same and far < TOO_CLOSE and s not in alike:
            alike[s] = t
            how_far[t] = far + found[t] * min(map(len, targets))   # here it matters more how close it is than how common
    for t in ranked[:3000]:
        s = tuple(sounds_of(t, say))
        if t not in close and s not in same and s not in alike:
            out.setdefault(s, t)

    def too_close(text, others):
        return any(distance(sounds_of(text, say), sounds_of(o, say), swaps, skips) < TOO_CLOSE for o in others)

    return sorted(how_far, key=how_far.get), list(out.values()), too_close


def parts(spellings):
    """'my loyal slave' -> my loyal, loyal slave, my, loyal, slave"""
    out = {}
    for s in spellings:
        w = s.split()
        for size in range(len(w) - 1, 0, -1):
            for i in range(len(w) - size + 1):
                out[" ".join(w[i:i + size])] = True
    return [t for t in out if t not in spellings]


def wake_word_lines(spellings, alike, heard, add):
    """The part of the notes about phrases to add to the wake word. `heard`: how many voices the model woke up for.
    `add`: the ones for the ready-to-paste line."""
    lines = ["### What sounds just like it", ""]
    if not alike:
        return lines + ["No other common words sound close enough to add to the wake word."]
    lines += ["So close that it can hardly be told apart. Said fast or with an accent, your wake word can sound like this, "
              "so adding some of these can help it hear you.", ""]
    if heard:
        lines += ["| Phrase | Your newest model hears it |", "|---|---|"]
        lines += [f"| {t} | {heard[t]} of {VOICES} voices |" for t in alike]
    else:
        lines += [f"- {t}" for t in alike]
    if add:
        lines += ["", "To add the likeliest ones, copy this into **Wake word** when you make it (take out anything you say in "
                  "everyday talk, because it will wake up for all of these):", "", "```", ", ".join(spellings + add), "```"]
    elif heard and min(heard.values()) == VOICES:
        lines += ["", "It hears all of these already, so there is nothing to add."]
    else:
        lines += ["", f"You already have {len(spellings)} ways to say it. More would leave too few training clips for each."]
    return lines


def main():
    p = argparse.ArgumentParser()
    p.add_argument("work")
    p.add_argument("phrase")
    p.add_argument("out")
    p.add_argument("notes")
    p.add_argument("--model", default="")
    p.add_argument("--also", default="", help="phrases to test as well (what was typed in Don't wake up for)")
    p.add_argument("--typed", default="", help="the phrase with its capitals, for the line to copy")
    a = p.parse_args()

    def split(text):
        return [t.strip() for t in text.split(",") if t.strip()]

    from piper_phonemize import phonemize_espeak
    spellings = split(a.phrase)
    also = [t for t in dict.fromkeys(split(a.also)) if t not in spellings]
    alike, ranked, too_close = candidates(spellings, lambda t: phonemize_espeak(t, "en-us"))
    ranked = [t for t in ranked if t not in also]
    alike = varied([t for t in alike if not too_close(t, also)], ALIKE, most=2, free={w for s in spellings for w in s.split()})
    clips = os.path.join(a.work, "soundalike-clips")
    shutil.rmtree(clips, ignore_errors=True)
    lines = ["### What could wake it up by mistake", ""]
    heard = {}

    if a.model:
        alike = [t for t in alike if t not in parts(spellings)]
        tested = list(dict.fromkeys(also + parts(spellings) + varied(ranked, TESTED, most=8)))
        texts = tested + alike
        listener = Listener(a.work, a.model)
        make_clips(a.work, texts, clips, VOICES)
        scores = np.array([[listener.best_score(os.path.join(clips, f"{i}_{v}.wav")) for v in range(VOICES)]
                           for i in range(len(texts))])
        woke = (scores >= .5).sum(1)
        heard = {t: int(woke[texts.index(t)]) for t in alike}
        order = sorted(range(len(tested)), key=lambda i: (-woke[i], i))   # then the likeliest to be said
        guilty = [i for i in order if woke[i]]
        shown = varied([texts[i] for i in guilty], SHOWN)
        lines += [f"Tested with your newest model of this phrase: {VOICES} made-up voices said {len(tested)} phrases that "
                  f"sound close, and {len(guilty)} of them woke it up at least once.", ""]
        if shown:
            lines += ["| Phrase | Woke it up |", "|---|---|"]
            lines += [f"| {t} | {woke[texts.index(t)]} of {VOICES} voices |" for t in shown]
            lines.append("")
        for t in also:
            lines.append(f"- You typed **{t}**: woke it up for {woke[texts.index(t)]} of {VOICES} voices.")
        best_voice = {t: int(scores[texts.index(t)].argmax()) for t in shown + alike}
    else:
        shown = varied(ranked, SHOWN)
        texts = shown[:CLIPS] + alike
        if texts:
            make_clips(a.work, texts, clips, 1)
        lines += ["Predicted from how the phrase sounds, closest first. This is a guess, not a test: there is no finished "
                  "model of this phrase yet. Make one, then run listen again with the same spelling to test it for real.", ""]
        lines += [f"- {t}" for t in shown]
        best_voice = {t: 0 for t in shown + alike}

    def keep_clips(phrases, name):
        folder = os.path.join(a.out, name)
        os.makedirs(folder, exist_ok=True)
        for n, t in enumerate(phrases, 1):
            shutil.copy(os.path.join(clips, f"{texts.index(t)}_{best_voice[t]}.wav"),
                        os.path.join(folder, f"{n:02d}_{t.replace(' ', '_')}.wav"))

    missed = [t for t in alike if heard.get(t, 0) < VOICES]
    add = missed[:max(0, WAYS - len(spellings))]
    # never both "wake up for halo bot" and "don't wake up for halo but"
    suggested = varied([t for t in shown if not too_close(t, add)], SUGGESTED, most=2)
    if suggested:
        lines += ["", "To teach it to ignore the likeliest ones, copy this into **Don't wake up for** when you make the wake "
                  "word (take out anything you'd say to wake it up):", "", "```", ", ".join(suggested), "```"]
        keep_clips(shown[:CLIPS], "might-wake-it-up")
    elif shown:
        keep_clips(shown[:CLIPS], "might-wake-it-up")
        lines += ["", "All of these are very close to what you can add to the wake word, so there is nothing to copy."]
    elif a.model:
        lines.append("Nothing to add to **Don't wake up for**.")
    else:
        lines.append("No common words sound close to it.")
    lines = wake_word_lines(split(a.typed) or spellings, alike, heard, add) + [""] + lines
    if alike:
        keep_clips(alike, "sounds-just-like-it")
    with open(a.notes, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
