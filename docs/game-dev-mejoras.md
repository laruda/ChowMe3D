# Mejoras para desarrollo de juegos en Chowme 3D

Registro de las ideas de game development implementadas, ordenadas por la sección donde viven.

## Fase 1 — Núcleo de exportación (`src/Chowme.Core/Export`)

- **Perfiles de exportación por motor**: `ExportProfile` y `ExportProfiles` guardan perfiles personalizados en `%APPDATA%\Chowme\export-profiles.json`. Incluidos: Default (FBX 30), Unity (FBX 30, nombres `Armature|Nombre`, prefijos y pesos limpios, texturas PNG + Metallic-Smoothness), Unreal (FBX 30, Z-up, texturas PNG + ORM) y Godot (GLB 30).
- **Ejes, escala y orientación**: `ExportOptions` aplica Y-up/Z-up, frente `-Z`/`+Z`/`+X` y multiplicador de escala. El procesado usa un nodo raíz `ChowmeExportRoot` y nunca modifica el modelo cargado.
- **Limpieza para motor**: quita prefijos de huesos (`mixamorig:`, `Armature|`, etc.), elimina pesos menores de 0.1 %, normaliza pesos y quita huesos sin peso de las pieles.
- **Texturas y mapas empaquetados**: `TexturePackager` guarda BaseColor, Normal (con opción de invertir el canal verde para DirectX) y Emissive como PNG en `<nombre>_Textures`, además de ORM (Unreal: R=oclusión, G=rugosidad, B=metálico) o Metallic-Smoothness (Unity: R=metálico, A=suavidad).
- **LODs**: `MeshLodGenerator` genera LOD1 (50 %) y LOD2 (25 %) agrupando vértices en una rejilla y colapsando triángulos degenerados; se añaden al export como `_LOD1`/`_LOD2`.
- **Colliders**: `ColliderGenerator` crea cápsulas para columna, cabeza, brazos y piernas a partir del mapeo humanoide (o una caja `COL_Body` si no hay mapeo), las añade al export como nodos `COL_` con material verde y escribe `<nombre>_colliders.json`.
- **Lógica fuera de la ventana**: `ExportOptionCodec`/`ExportOptionValues` convierten opciones a textos de ajustes y UI; `ExportProfileCatalog` gestiona los perfiles personalizados en disco; `ExportSettingsAdapter` conecta ambos con `settings.json`.
- **Curvas de morph targets**: `AnimationData.MorphChannels` con `MorphChannelData`/`MorphKeyData`; `SceneAnimator` las evalúa, FBX las escribe como curvas `DeformPercent` sobre los BlendShapeChannel y GLB como canales `weights`.
- **Root motion**: `RootMotion.Split` separa cada animación en `_InPlace` (sin desplazamiento horizontal) y `_RootMotion` (solo desplazamiento de la raíz).

## Fase 2 — Exportación en Yoink (`YoinkWindow`)

La tarjeta **Exportación para motores** de la columna izquierda contiene:

- Selector de perfil, con botones Guardar y Borrar (solo perfiles personalizados).
- Ejes, escala, frente y nombres de animación.
- Quitar prefijos, limpiar pesos e invertir verde de normales.
- Texturas: ninguna, PNG, ORM (Unreal) o Metallic-Smoothness (Unity); los dos modos empaquetados guardan también las texturas PNG.
- LODs (0, 1 o 2).
- Añadir colliders y separar root motion.

Todas las opciones se guardan en `settings.json` y se aplican a las tres rutas de exportación (Exportar, Exportar solo esta y Exportar al cerrar), incluido el modo lote.

En la tarjeta de animaciones del target, el botón **Comparar** mide la diferencia de pose entre las dos animaciones elegidas en los desplegables A/B (nodos, giro medio y máximo en grados, diferencia de posición media y máxima).

## Fase 3 — Inspección técnica (`StatsWindow`)

La sección **Revisión para juego (QA)** de la ventana de estadísticas muestra:

- Triángulos, huesos, influencias por vértice (máximo 4 y vértices sin peso).
- Huesos sin peso, normales no válidas y triángulos degenerados.
- Texturas que no son potencia de 2 y tamaño máximo de textura.
- Materiales, morph targets por malla, altura (1 unidad = 1 metro) y desvío del pivote.
- Vista previa de triángulos de LOD1 y LOD2.

El botón **Exportar informe QA** guarda el informe en `.txt` o `.json` (incluye estado `ok`/`warn`, valor y detalle de cada comprobación).

## Fase 4 — Presentación (`MainWindow`, `Renderer`)

- Botón de barra de herramientas **PNG transparente**: guarda la captura sin fondo, rejilla, gizmo ni superposiciones, conservando luces y sombras. Se recuerda en `settings.json` (`TransparentScreenshot`).
- Botón **Giro 360°**: guarda un GIF de 36 fotogramas (640×640, 12 fps) girando la cámara alrededor del modelo; respeta la opción de fondo transparente.

## Fase 6 — Más ideas (comprobación de bucle, unión, hoja de sprites, vídeo y varios orígenes)

- **Comprobador de bucle (`LoopCloser`)**: compara el primer y el último fotograma de una animación (nodos, giro medio y máximo en grados, diferencia de posición media y máxima) y dice si el bucle cierra. El botón **Cerrar bucle** de Yoink añade una copia de la animación seleccionada con el último fotograma igual al primero.
- **Unir con fundido (`AnimationComposer.JoinWithCrossfade`)**: reproduce A y después B con un fundido (cruce) de la duración indicada en el punto de unión. Botón **Unir** en Yoink, usando las animaciones A y B y el campo "Fundido (s)". El resultado se añade como una animación más, deshacible con Ctrl+Z.
- **Hoja de sprites 360° (`Renderer.SaveTurntableSheet`)**: guarda 36 vistas del giro en una hoja PNG transparente de 6×6 (256 px por vista), con el alfa sin premultiplicar. Botón **Hoja 360°** en la barra de herramientas principal.
- **Vídeo MP4 (`Mp4Writer`, `Renderer.SaveTurntableVideo`, `Renderer.SaveAnimationVideo`)**: escribe un MP4 H.264 usando Windows Media Foundation (sin herramientas externas). Botón **Vídeo** en la barra principal, con dos opciones: giro 360° (72 fotogramas a 24 fps) o animación actual (a 30 fps).
- **Varios orígenes en Yoink**: se pueden cargar varios modelos source (botón **Añadir origen…** con selección múltiple, o soltando varios archivos sobre la tarjeta de source), cada uno con su propio mapeo de huesos. La lista de orígenes elige el activo (mapeo y vista previa). La lista de animaciones del source muestra todas las de todos los orígenes, cada una con su archivo cuando hay más de uno; al añadir o probar una animación se usa el mapeo de su origen. Quitar un origen quita también las animaciones añadidas que salieron de él. Soltar varios archivos sobre el target carga el primero como target y el resto como orígenes. Al exportar en lote cada animación sale con el perfil de exportación activo.

## Fase 5 — Textos y pruebas

- Textos nuevos en ES/EN/JA con la misma cantidad de claves (1196 por idioma).
- Pruebas nuevas en `--retarget-test`: perfiles, ejes y escala, limpieza de rig, empaquetado de texturas, LODs, colliders, root motion, curvas de morph, comparador de animaciones y QA.
- Claves de idioma: 1232 en ES/EN y 1232 en JA.
- Pruebas de la Fase 6: `loop-check-close`, `compose-join`, `presentation-sheet`, `presentation-video` y `presentation-anim-video`.
