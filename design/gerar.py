"""Gera src/Assets/koala.ico e src/Assets/koala.png a partir de icone.svg (48 px ou mais) e icone-pequeno.svg (até 40 px)."""
import pathlib, subprocess, tempfile
from concurrent.futures import ThreadPoolExecutor
from PIL import Image
here = pathlib.Path(__file__).resolve().parent; src = here.parent / 'src' / 'Assets'
chrome = r'C:\Program Files\Google\Chrome\Application\chrome.exe'
def render(name):
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as t:
        out = pathlib.Path(t) / 'o.png'
        subprocess.run([chrome, '--headless=new', '--disable-gpu', f'--user-data-dir={t}/p', '--default-background-color=00000000',
                        '--window-size=1024,1024', f'--screenshot={out}', (here / name).as_uri()], capture_output=True, timeout=40, check=True)
        return Image.open(out).convert('RGBA').copy()
with ThreadPoolExecutor(2) as ex: big, small = ex.map(render, ['icone.svg', 'icone-pequeno.svg'])
big = big.crop((36, 36, 988, 988))  # sem a folga em volta, que só encolhe o ícone
sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
images = [(small if z <= 40 else big).resize((z, z), Image.LANCZOS) for z in sizes]
images[-1].save(src / 'koala.ico', format='ICO', sizes=[(z, z) for z in sizes], append_images=images[:-1], bitmap_format='bmp')
big.resize((256, 256), Image.LANCZOS).save(src / 'koala.png')
big.resize((1024, 1024), Image.LANCZOS).save(here / 'icone.png')
# folha de conferência: bandeja escura e clara, em tamanho real e ampliada
sheet = Image.new('RGB', (1180, 420), '#20272b'); sheet.paste('#f0f2f3', (0, 330, 1180, 420)); x = 20
for z, im in zip(sizes, images):
    if z <= 64: sheet.paste(im, (x, 20), im); sheet.paste(im, (x, 345), im); x += z + 22
x = 20
for im in images[:4]: b = im.resize((200, 200), Image.NEAREST); sheet.paste(b, (x, 105), b); x += 220
sheet.paste(images[-1], (900, 30), images[-1]); sheet.save(here / 'folha.png')
