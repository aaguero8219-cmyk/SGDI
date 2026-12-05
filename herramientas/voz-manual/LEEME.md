# Narración del manual interactivo

Los guiones de las lecciones están en `backend/src/Sgdi.Api/Manual/manual.json`. El mismo archivo alimenta la pantalla `/manual` y la asistente.
Estos scripts generan la narración con Azure Speech: voz `es-CR-MariaNeural` y avatar `lisa` (estilo `graceful-sitting`).

| Script | Qué hace | Salida |
| --- | --- | --- |
| `voz_manual.py` | Graba el audio de cada lección (MP3). | `frontend/public/manual/audio/<recorrido>-<leccion>.mp3` |
| `avatar_manual.py` | Crea el video con avatar mediante síntesis por lotes y lo descarga (MP4). | `frontend/public/manual/videos/<recorrido>-<leccion>.mp4` |

## Requisitos

- Python 3.
- Una sesión de Azure CLI (`az login`) con acceso al recurso de voz.

La clave se lee al vuelo con `az cognitiveservices account keys list` y no se guarda en ningún archivo. Para usar otro recurso, defina `SGDI_VOZ_RECURSO` y `SGDI_VOZ_GRUPO`.

## Uso

Grabar los audios:

```powershell
python herramientas/voz-manual/voz_manual.py
```

Generar los videos con avatar:

```powershell
python herramientas/voz-manual/avatar_manual.py
```

- **Archivos existentes:** se saltan.
- **Cambio de guion:** si cambia el guion de una lección, borre su MP3 y su MP4 y vuelva a correr. Para la voz también puede usar `--todo`.
- **Reproductor:** usa el video; si no está, usa el audio; si tampoco está, muestra la transcripción.
- **Publicar sin videos:** para aligerar la imagen, configure `Manual:Videos=false` en la API.
