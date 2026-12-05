"""Graba la narracion de cada leccion del manual con Azure Speech (es-CR-MariaNeural) en MP3.

Uso: python voz_manual.py [--todo] [claves...]   (clave = <recorrido>-<leccion>)
Destino: frontend/public/manual/audio/<recorrido>-<leccion>.mp3 (los existentes se saltan, salvo --todo).
El audio es la alternativa del reproductor cuando no hay video del avatar.
"""
import os, sys, time, urllib.request, urllib.error
from xml.sax.saxutils import escape
sys.path.insert(0, os.path.dirname(__file__))
from avatar_manual import RAIZ, lecciones, token

DESTINO = RAIZ + '/frontend/public/manual/audio'
URL = 'https://eastus2.tts.speech.microsoft.com/cognitiveservices/v1'


def ssml(texto):
    return ('<speak version="1.0" xmlns="http://www.w3.org/2001/10/synthesis" xml:lang="es-CR">'
            '<voice name="es-CR-MariaNeural"><prosody rate="-4%">' + escape(texto) + '</prosody></voice></speak>')


def grabar(texto, tok):
    req = urllib.request.Request(URL, data=ssml(texto).encode('utf-8'), method='POST', headers={
        'Ocp-Apim-Subscription-Key': tok,
        'Content-Type': 'application/ssml+xml',
        'X-Microsoft-OutputFormat': 'audio-24khz-48kbitrate-mono-mp3',
        'User-Agent': 'manual-sgdi',
    })
    for _ in range(4):
        try:
            with urllib.request.urlopen(req, timeout=120) as r:
                return r.read()
        except urllib.error.HTTPError as e:
            if e.code == 429:
                time.sleep(10)
                continue
            print('  ', e.code, e.read()[:200])
            break
    return None


def main():
    os.makedirs(DESTINO, exist_ok=True)
    args = sys.argv[1:]
    todo = '--todo' in args
    filtro = {a for a in args if not a.startswith('--')}
    tok = token()
    hechos = 0
    for clave, titulo, guion in lecciones():
        if filtro and clave not in filtro:
            continue
        ruta = f'{DESTINO}/{clave}.mp3'
        if os.path.exists(ruta) and not todo:
            continue
        audio = grabar(guion, tok)
        if not audio:
            sys.exit(f'No se pudo grabar {clave}')
        open(ruta, 'wb').write(audio)
        hechos += 1
        print('grabado', clave, len(audio) // 1024, 'KB', flush=True)
    print('listo:', hechos, 'grabados')


if __name__ == '__main__':
    main()
