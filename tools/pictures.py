"""Draws the pictures shipped with a rule system: its creatures, the named characters of its content and its ready-made characters.

    python tools/pictures.py Srd521                       draws what is missing
    python tools/pictures.py Srd521 --only wolf,goblin-boss --force   draws these again (after changing their prompt or seed)
    python tools/pictures.py Srd521 --sheet out.jpg --only ...        a contact sheet, to look at many at once

The prompts are in systems/<system>/pictures/prompts.json: { "style": { "monsters": "... {0} ...", "npcs": ... }, "monsters": { "<id>": "prompt" or
{ "prompt": "...", "seed": n } }, "npcs": { "<content id>/<npc id>": ... }, "characters": { "<name>": ... } }. The pictures go to the static files of the system
(wwwroot/portraits/monsters/<id>.webp, wwwroot/portraits/npcs/<content id>/<npc id>.webp), which the page fetches one by one; those of the ready-made
characters (drawn in the style of the npcs) to Characters/Portraits/<name>.jpg, embedded in the assembly and copied into the games they start.
Needs Pillow and stable-diffusion.cpp's sd-server (http://127.0.0.1:1235) with the recipe of Z-Image Turbo.
"""
import argparse, base64, io, json, math, pathlib, sys, time, urllib.request, zlib

ROOT = pathlib.Path(__file__).resolve().parent.parent
NEGATIVE = "text, letters, numbers, watermark, signature, frame, border, blurry, lowres, deformed, extra limbs, bad anatomy, cropped head"


def call(server, path, body=None):
    request = urllib.request.Request(server + path, json.dumps(body).encode() if body is not None else None, {"Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=60) as response:
        return json.load(response)


def draw(server, recipe, prompt, seed):
    job = call(server, "/sdcpp/v1/img_gen", {"prompt": prompt, "negative_prompt": NEGATIVE, "width": 512, "height": 640, "seed": seed, "model": {"recipe": recipe}})
    while job["status"] not in ("completed", "failed", "cancelled"):
        time.sleep(0.5)
        job = call(server, "/sdcpp/v1/jobs/" + job["id"])
    if job["status"] != "completed":
        raise RuntimeError(job.get("error") or job["status"])
    return base64.b64decode(job["result"]["images"][0]["b64_json"].split(",")[-1])


def main():
    from PIL import Image, ImageDraw
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("system")
    p.add_argument("--only", help="ids separated by commas (a creature, <content>/<npc>, a ready-made character)")
    p.add_argument("--force", action="store_true", help="draw again what is already there")
    p.add_argument("--sheet", help="write a contact sheet of the pictures instead of drawing")
    p.add_argument("--server", default="http://127.0.0.1:1235")
    p.add_argument("--recipe", default="soroto-z-image-turbo")
    a = p.parse_args()
    folder = ROOT / "systems" / a.system
    prompts = json.loads((folder / "pictures" / "prompts.json").read_text(encoding="utf-8"))
    out = folder / "src" / f"Rpg.Systems.{a.system}" / "wwwroot" / "portraits"
    wanted = set(a.only.split(",")) if a.only else None
    ready_made = out.parent.parent / "Characters" / "Portraits"
    work = [(kind, key, entry if isinstance(entry, dict) else {"prompt": entry}, ready_made / f"{key}.jpg" if kind == "characters" else out / kind / f"{key}.webp")
            for kind in ("monsters", "npcs", "characters") for key, entry in prompts.get(kind, {}).items() if wanted is None or key in wanted]
    if wanted and (unknown := wanted - {w[1] for w in work}):
        sys.exit(f"No prompt for: {', '.join(sorted(unknown))}")
    if a.sheet:
        work = [w for w in work if w[3].exists()]
        columns, w, h = 10, 192, 240
        sheet = Image.new("RGB", (columns * w, math.ceil(len(work) / columns) * (h + 14)), "white")
        pen = ImageDraw.Draw(sheet)
        for i, (_, key, _, path) in enumerate(work):
            x, y = i % columns * w, i // columns * (h + 14)
            sheet.paste(Image.open(path).convert("RGB").resize((w, h)), (x, y))
            pen.text((x + 2, y + h), key[-31:], fill="black")
        sheet.save(a.sheet, quality=88)
        return
    work = [w for w in work if a.force or not w[3].exists()]
    for i, (kind, key, entry, path) in enumerate(work, 1):
        start = time.time()
        # The same prompt and seed draw the same picture again.
        picture = draw(a.server, a.recipe, prompts['style']['npcs' if kind == 'characters' else kind].replace('{0}', entry['prompt']), entry.get("seed", zlib.crc32(key.encode()) % 2**31))
        path.parent.mkdir(parents=True, exist_ok=True)
        Image.open(io.BytesIO(picture)).convert("RGB").resize((384, 480), Image.LANCZOS).save(path, quality=85 if path.suffix == '.jpg' else 78, method=6)
        print(f"{i}/{len(work)} {kind}/{key} {time.time() - start:.0f} s, {path.stat().st_size // 1024} KB", flush=True)


if __name__ == "__main__":
    main()
