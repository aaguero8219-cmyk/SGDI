"""Genera los videos de las lecciones narradas del manual con el avatar de Azure Speech (sintesis por lotes).

Uso: python avatar_manual.py [solo-estas-claves...]   (clave = <recorrido>-<leccion>)
Lee las lecciones de backend/src/Sgdi.Api/Manual/manual.json, crea un trabajo por leccion (avatar lisa, voz
es-CR-MariaNeural, mp4 h264) y descarga cada resultado en frontend/public/manual/videos/<recorrido>-<leccion>.mp4.
Los que ya existen se saltan: para regenerar uno, borre su archivo. Requiere sesion de Azure CLI (az login) con acceso
al recurso de voz; la clave se lee al vuelo y no se guarda en ningun archivo.
Variables opcionales: SGDI_VOZ_RECURSO (speech-innovasoft), SGDI_VOZ_GRUPO (rg-innovasoft).
"""
import json, os, subprocess, sys, time, urllib.request, urllib.error

RAIZ = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..')).replace(os.sep, '/')
FUENTE = RAIZ + '/backend/src/Sgdi.Api/Manual/manual.json'
DESTINO = RAIZ + '/frontend/public/manual/videos'
RECURSO = os.environ.get('SGDI_VOZ_RECURSO', 'speech-innovasoft')
GRUPO = os.environ.get('SGDI_VOZ_GRUPO', 'rg-innovasoft')
ENDPOINT = f'https://{RECURSO}.cognitiveservices.azure.com'
API = '2024-08-01'
PREFIJO = 'manual-sgdi-v1-'


def token():
    az = 'az.cmd' if os.name == 'nt' else 'az'
    r = subprocess.run([az, 'cognitiveservices', 'account', 'keys', 'list', '-n', RECURSO, '-g', GRUPO, '--query', 'key1', '-o', 'tsv'],
                       capture_output=True, text=True)
    if r.returncode != 0:
        sys.exit('No hay sesion de Azure o no se pudo leer la clave del recurso de voz: ' + r.stderr.strip()[:300])
    return r.stdout.strip()


def lecciones():
    """(clave, titulo, guion) de cada leccion, en el orden del manual."""
    m = json.load(open(FUENTE, encoding='utf-8'))
    return [(f"{r['clave']}-{l['clave']}", l['titulo'], l['guion']) for r in m['recorridos'] for l in r['lecciones']]


def pedir(metodo, ruta, tok, cuerpo=None):
    datos = json.dumps(cuerpo).encode('utf-8') if cuerpo is not None else None
    req = urllib.request.Request(ENDPOINT + ruta, data=datos, method=metodo,
                                 headers={'Ocp-Apim-Subscription-Key': tok, 'Content-Type': 'application/json'})
    with urllib.request.urlopen(req, timeout=60) as r:
        return json.loads(r.read() or b'{}')


def crear(clave, guion, tok):
    cuerpo = {
        'inputKind': 'PlainText',
        'inputs': [{'content': guion}],
        'synthesisConfig': {'voice': 'es-CR-MariaNeural', 'speakingRate': '-4%'},
        'avatarConfig': {
            'talkingAvatarCharacter': 'lisa', 'talkingAvatarStyle': 'graceful-sitting',
            'videoFormat': 'mp4', 'videoCodec': 'h264', 'subtitleType': 'none',
            # Fondo claro como el del reproductor del manual.
            'backgroundColor': '#E9EEF6FF', 'bitrateKbps': 420,
            'crop': {'topLeft': {'x': 620, 'y': 80}, 'bottomRight': {'x': 1300, 'y': 1080}},
        },
    }
    while True:
        try:
            return pedir('PUT', f'/avatar/batchsyntheses/{PREFIJO}{clave}?api-version={API}', tok, cuerpo)
        except urllib.error.HTTPError as e:
            if e.code == 429:
                time.sleep(20)
                continue
            raise SystemExit(f'{clave}: {e.code} {e.read()[:400]!r}')


def main():
    os.makedirs(DESTINO, exist_ok=True)
    todas = lecciones()
    filtro = set(sys.argv[1:])
    pendientes = [l for l in todas if (not filtro or l[0] in filtro) and not os.path.exists(f'{DESTINO}/{l[0]}.mp4')]
    print(f'{len(todas)} lecciones; por generar {len(pendientes)}', flush=True)
    tok = token()
    for clave, titulo, guion in pendientes:
        try:
            estado = pedir('GET', f'/avatar/batchsyntheses/{PREFIJO}{clave}?api-version={API}', tok).get('status')
        except urllib.error.HTTPError:
            estado = None
        if estado in (None, 'Failed'):
            if estado == 'Failed':
                pedir('DELETE', f'/avatar/batchsyntheses/{PREFIJO}{clave}?api-version={API}', tok)
            crear(clave, guion, tok)
            print('creado', clave, len(guion.split()), 'palabras', flush=True)
            time.sleep(16)
    faltan = {l[0] for l in pendientes}
    inicio = time.time()
    while faltan and time.time() - inicio < 3600:
        for clave in sorted(faltan):
            r = pedir('GET', f'/avatar/batchsyntheses/{PREFIJO}{clave}?api-version={API}', tok)
            st = r.get('status')
            if st == 'Succeeded':
                urllib.request.urlretrieve(r['outputs']['result'], f'{DESTINO}/{clave}.mp4')
                print('listo', clave, os.path.getsize(f'{DESTINO}/{clave}.mp4') // 1024, 'KB', flush=True)
                faltan.discard(clave)
            elif st == 'Failed':
                print('fallo', clave, json.dumps(r.get('properties', {}).get('error', r))[:300], flush=True)
                faltan.discard(clave)
        if faltan:
            time.sleep(30)
    print('pendientes:', sorted(faltan) or 'ninguno', flush=True)


if __name__ == '__main__':
    main()
