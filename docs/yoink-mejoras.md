# Plan de mejoras de Yoink (ideas 1–18)

Documento de trabajo de las mejoras aprobadas de la ventana **Yoink**.
Cada punto indica el objetivo, los cambios principales, los archivos que se tocan y cómo se comprueba.

Estado actual: **Fases A, B, C y D implementadas** (ideas 1–18).

## Estado base (ya implementado)

- Ventana redimensionable y móvil: `WindowChrome` con borde de redimensionado, botones de minimizar/maximizar/cerrar, tamaño inicial grande (1480×920) y mínimo 1040×680. Divisor entre el panel de configuración y la vista previa.
- Vista comparativa target + source: dos visores lado a lado, botón **Comparar** para mostrar u ocultar el source y divisor entre ambos. La cámara sincroniza el ángulo (yaw, pitch, proyección) pero cada modelo mantiene su encuadre.
- Botón **Sincronizar** (activado por defecto): el source manda el tiempo y el target reproduce la animación del source retargetizada al target en el mismo instante, fotograma a fotograma. La animación retargetizada es una copia temporal: no aparece en la lista de animaciones del target y no se exporta. Cambiar el mapeo o el source la regenera. Si no hay mapeo o no hay target, el target no reproduce nada. Play/Pausa y Ajustar afectan a los dos visores, y ambos mantienen el mismo estado al activar o desactivar Sincronizar. Con Sincronizar desactivado, cada modelo reproduce su propia animación seleccionada.
- El source muestra la animación correspondiente cuando se prueba una animación, cuando se selecciona una añadida o cuando existe una animación original del target con el mismo nombre.
- Reglas del proyecto: responder en español, app offline, solo Windows, salida FBX, japonés sin cambios, UI en ES/EN/JA con paridad de claves.

## Orden recomendado

| Fase | Ideas | Motivo | Estado |
|---|---|---|---|
| A | 1, 2, 3, 4, 5, 6, 7, 8 | Mejoran la preparación y comparación de animaciones. | Implementada |
| B | 9, 10, 11, 12 | Exportación y compatibilidad con otros programas. | Implementada |
| C | 13, 14, 15 | Perfiles y flujo de trabajo repetido. | Implementada (idea 15 sin visor dividido) |
| D | 16, 17, 18 | Calidad de vida y atajos. | Implementada |

## Fase A — Animaciones y comparación (implementada)

Todas las ideas de esta fase están implementadas: compilan en Release sin errores, pasan `--retarget-test` y los textos nuevos tienen paridad ES/EN/JA (184 claves `yoink.*`). La interfaz nueva no se vio en pantalla.

### 1. Dedos de la mano y mapeo de dedos del pie cuando faltan (implementada)
- Objetivo: añadir huesos de dedos de la mano y usar el hueso de pie como dedos cuando el target no tiene `Toes`.
- Cambios: `HumanBoneId` y `AllBones` ampliados a 52 huesos (22 del cuerpo y 30 de dedos, 3 por dedo); alias ES/EN/JA de dedos (`pulgar`, `índice`, `meñique`, `親指`, `人差し指`, etc.) generados por `BuildFingerRules()`; si `Toes` no existe en el target, `Detect` asigna `Foot` en su lugar; el retargeting evita canales duplicados cuando varios huesos comparten nodo destino.
- Archivos: `src/Chowme.Core/Retargeting/Humanoid.cs`, `AnimationRetargeter.cs`, `Loc.cs`, `LocJa.cs`, pruebas de `tests/Chowme.Tests/Program.cs`.
- Comprobación: cumplida. Pruebas `fingers-vrm` (52/52), `fingers-multilingual` y `toes-fallback-foot` en `--retarget-test`; `retarget-channels` sin nodos destino duplicados (34 nodos destino, 36 huesos mapeados).

### 2. Ajuste de tiempo: velocidad, recorte y bucle (implementada)
- Objetivo: antes de añadir una animación, cambiar su velocidad, recortar el inicio o el final y repetirla en bucle.
- Cambios: controles en la tarjeta de la animación seleccionada (velocidad 0.25×–2×, inicio y fin en segundos, casilla de bucle, repeticiones y desfase); `AnimationRetargeter.AdjustTime` recorta, escala el tiempo, aplica el desfase y concatena repeticiones; los ajustes se guardan por `AddedTake` y se reaplican al regenerar por cambio de mapeo. El panel ajusta la animación añadida seleccionada o prepara la siguiente prueba/alta.
- Archivos: `YoinkWindow.xaml/.cs`, `AnimationRetargeter.cs`, claves de idioma.
- Comprobación: cumplida. Pruebas `adjust-speed`, `adjust-trim`, `adjust-loop` y `adjust-advance` en `--retarget-test`; UI no vista en pantalla.

### 3. Desfase de tiempo y desplazamiento de raíz (implementada)
- Objetivo: retrasar o adelantar la animación y mover las caderas (Hips) en X/Y/Z para centrar al personaje.
- Cambios: campos de desfase (segundos) y de desplazamiento de raíz (3 ejes) por animación añadida; `AdjustTime` aplica el desfase; `AnimationRetargeter.OffsetRoot` suma el desplazamiento a la traslación de `Hips` en el retargeting.
- Archivos: `YoinkWindow.xaml/.cs`, `AnimationRetargeter.cs`.
- Comprobación: cumplida. Pruebas `adjust-delay`, `adjust-advance` y `root-offset` en `--retarget-test`. No se comprobó el FBX exportado a mano.

### 4. Línea de tiempo en la vista previa (implementada)
- Objetivo: barra para mover el tiempo a mano y ver la pose actual, con un botón para volver a la pose de reposo.
- Cambios: `Slider`, texto de tiempo y botón "Reposo" bajo la vista previa; al mover la barra se pausa y se fija el tiempo en ambos visores; el texto muestra `t/duración`; "Reposo" llama a `SelectAnimation(-1)` en el target.
- Archivos: `YoinkWindow.xaml/.cs`, `ViewportHost.cs` (ya expone `SetAnimationTime`).
- Comprobación: implementada; la UI no se vio en pantalla.

### 5. Pose fija o mezcla de dos animaciones del target (implementada)
- Objetivo: añadir al target una pose fija o una mezcla de dos animaciones existentes sin depender de una animación del source.
- Cambios: botones "Pose fija" y "Mezclar" en la tarjeta del target; "Pose fija" crea una animación de 1 fotograma con la pose actual (`AnimationComposer.BuildPose`); "Mezclar" elige dos animaciones del target y un factor de mezcla (`AnimationComposer.Blend`); el resultado se añade a las animaciones añadidas con nombre único.
- Archivos: `YoinkWindow.xaml/.cs`, nuevo `src/Chowme.Core/Retargeting/AnimationComposer.cs`, `Loc.cs`, `LocJa.cs`.
- Comprobación: cumplida. Pruebas `compose-pose` y `compose-blend` en `--retarget-test`; UI no vista en pantalla.

### 6. Renombrar animaciones añadidas (implementada)
- Objetivo: poner nombre propio a cada animación añadida antes de exportar.
- Cambios: botón "Renombrar" y doble clic en la lista de animaciones del target sobre una añadida; diálogo de texto propio (`RenameDialog`); nombre único validado con `UniqueAnimName`; se actualizan `AddedTake.Name` y el nombre de la animación generada.
- Archivos: `YoinkWindow.xaml/.cs`.
- Comprobación: implementada; la UI no se vio en pantalla.

### 7. Resaltar el hueso elegido en la vista previa (implementada)
- Objetivo: al elegir un hueso en el mapeo, verlo resaltado en el modelo target o source.
- Cambios: `Renderer.SetHighlightNode` y `ViewportHost.SetHighlightNode` muestran una esfera de color sobre el nodo elegido; al cambiar el combo de target se resalta en el visor target y al cambiar el de source en el visor source; se limpia al elegir "(ninguno)" o al usar Auto-mapa.
- Archivos: `ViewportHost.cs`, `Renderer.cs`, `YoinkWindow.xaml.cs`.
- Comprobación: implementada; la UI no se vio en pantalla.

### 8. Auto-mapeo por jerarquía y posición (implementada)
- Objetivo: proponer un mapeo cuando los nombres no coinciden, usando la forma del esqueleto.
- Cambios: nuevo `RigShapeMapper.Assign(scene, map, threshold)` que puntúa candidatos por padres canónicos, altura y lado, y asigna solo si la confianza supera 0.30; se llama desde el botón Auto-mapa, después del mapeo por nombre (no desde `Detect`), y no cambia los huesos ya mapeados por nombre; el estado indica cuántos huesos se asignaron por forma.
- Archivos: nuevo `src/Chowme.Core/Retargeting/RigShapeMapper.cs`, `Humanoid.cs`, `YoinkWindow.xaml.cs`.
- Comprobación: cumplida. Pruebas `shape-mapping` (22/22) y `shape-no-change` en `--retarget-test`. Limitación: puede fallar en rigs de proporciones muy distintas.

## Fase B — Exportación (implementada)

Todas las ideas de esta fase están implementadas: compilan en Release sin errores, pasan `--retarget-test` y los textos nuevos tienen paridad ES/EN/JA (198 claves `yoink.*`). La interfaz nueva no se vio en pantalla y los archivos exportados no se revisaron en Blender.

### 9. Exportar GLB y VRM además de FBX (implementada)
- Objetivo: exportar el target animado también en glTF binario (`.glb`) y VRM cuando el target es humanoide.
- Cambios: selector de formato en la tarjeta de exportación (FBX, GLB, VRM); `GlbExporter` propio (JSON + binario, sin librerías externas) que escribe nodos, mallas, materiales, texturas PNG incrustadas, skinning, animaciones y morph targets; para VRM añade la extensión `VRMC_vrm` 1.0 con metadatos mínimos (`name`, `version`, `authors`, licencia y permisos) y `humanoid.humanBones` con los huesos mapeados en el target (los 3 huesos del pulgar se escriben como Metacarpal, Proximal y Distal). `SceneExporter` elige el escritor y la extensión. El FBX no cambia. El botón pasa a llamarse "Exportar…".
- Archivos: nuevo `src/Chowme.Core/Export/GlbExporter.cs`, nuevo `SceneExporter.cs`, `YoinkWindow.xaml/.cs`, `Loc.cs`, `LocJa.cs`, pruebas de `tests/Chowme.Tests/Program.cs`.
- Comprobación: cumplida en parte. Pruebas `glb-meshes`, `glb-skinned`, `glb-animations`, `glb-nodes`, `glb-duration`, `glb-channels`, `glb-mesh-names`, `glb-rest-pose` y `glb-pose-roundtrip` (ida y vuelta por el cargador del proyecto, diferencia 0); pruebas `vrm-extension` (VRMC_vrm 1.0, 36/36 huesos) y `vrm-needs-humanoid`; el FBX sigue pasando sus pruebas. No se comprobó abriendo el `.glb` o `.vrm` en Blender o en otro programa.

### 10. Conservar morph targets y blendshapes en FBX (implementada)
- Objetivo: exportar expresiones faciales (shape keys) en el FBX y animarlas si existen.
- Cambios: `FbxExporter` escribe un `Deformer` `BlendShape` sobre la geometría de la malla, y por cada morph target que modifica la malla una geometría `Shape` (posiciones absolutas, índices y normales) conectada a un `Deformer` `BlendShapeChannel` con `DeformPercent` igual al peso actual (0–1, en porcentaje). Los morph targets que no cambian la malla se omiten. `AnimationData` no tiene canales de morph, así que no se escriben curvas de morph. Los archivos sin morphs no cambian.
- Archivos: `src/Chowme.Core/Export/FbxExporter.cs`, pruebas de exportación.
- Comprobación: cumplida en parte. Pruebas `fbx-morph-shapes` (2 formas y 2 canales), `fbx-no-blendshape-without-morphs` y recarga del FBX con el cargador del proyecto (2 morph targets); no se comprobó en Blender.

### 11. Exportar rango de fotogramas y hornear a 30/60 fps (implementada)
- Objetivo: exportar solo un tramo de cada animación y elegir la frecuencia de muestreo.
- Cambios: campos "Fotograma inicial", "Fotograma final (0 = final)" y lista de FPS (30 o 60) en la tarjeta de exportación; `AnimationRetargeter.Resample` recorta y re-muestrea cada animación antes de exportarla. Los fotogramas se cuentan a los FPS elegidos; con el final en 0 se exporta toda la animación. Valores por defecto: 0, 0 y 30 fps.
- Archivos: `YoinkWindow.xaml/.cs`, `AnimationRetargeter.cs`.
- Comprobación: cumplida. Pruebas `resample-range` (duración 0,5 s y 16 claves), `resample-60fps` (61 claves a 60 fps) y `resample-half-range` (0,5 s a 60 fps). UI no vista en pantalla.

### 12. Exportación por lotes (implementada)
- Objetivo: generar un archivo por animación o un solo archivo con todas.
- Cambios: casilla "Un archivo por animación"; si está marcada se pide una carpeta y `SceneExporter.ExportBatch` escribe `<modelo>_<animación>.<ext>` por cada animación (misma extensión que el formato elegido). Los caracteres no válidos se sustituyen por `_` y los nombres repetidos reciben el sufijo ` (2)`, ` (3)`… sin releer el modelo.
- Archivos: `SceneExporter.cs`, `GlbExporter.cs`, `YoinkWindow.xaml/.cs`, `Loc.cs`, `LocJa.cs`.
- Comprobación: cumplida en parte. Pruebas `batch-export` (tres archivos GLB con nombres únicos) y `batch-name-sanitize`; el modo de un solo archivo usa el mismo exportador. UI no vista en pantalla.

## Fase C — Perfiles y flujo (implementada)

Todas las ideas de esta fase están implementadas: compilan en Release sin errores, pasan `--retarget-test` y los textos nuevos tienen paridad ES/EN/JA (215 claves `yoink.*`). La interfaz nueva no se vio en pantalla. La idea 15 no incluye el visor dividido (parte opcional).

### 13. Perfiles automáticos por rig y recientes (implementada)
- Objetivo: detectar el rig al cargar un modelo y aplicar el perfil guardado sin pulsar nada; mostrar perfiles recientes.
- Cambios: `YoinkProfileStore` guarda un índice de perfiles usados junto a la configuración (`%APPDATA%\Chowme\yoink-profiles.index.json`) con ruta, nombre, modelo target, modelo source y fecha de último uso; los perfiles se guardan por defecto en `%APPDATA%\Chowme\yoink-profiles`. Al cargar el target o el source, `TryAutoApplyProfile` busca el perfil más reciente que coincida por nombre de archivo (una coincidencia de target y source gana a una de un solo lado) y aplica solo los lados que coinciden. La tarjeta de mapeo tiene el desplegable "Perfiles recientes" y el estado indica el perfil aplicado.
- Archivos: `YoinkProfile.cs`, `AppSettings.cs`, `YoinkWindow.xaml/.cs`.
- Comprobación: cumplida en parte. Pruebas `profile-store-recent`, `profile-store-auto` (coincidencia por pareja, solo target y modelo desconocido), `profile-store-order` y `profile-auto-single-side` (un perfil solo de target no toca el mapa source). La recarga real de un modelo en la ventana no se vio en pantalla.

### 14. Compartir perfiles con versión y huesos opcionales (implementada)
- Objetivo: que un perfil guardado en un equipo sirva en otro modelo aunque falten huesos.
- Cambios: `Version` (2 en perfiles nuevos) y `Optional` por hueso en el JSON de `YoinkProfile`; los perfiles sin `Version` se leen como versión 1; una versión mayor que la admitida muestra un aviso y no se aplica. Los huesos de dedos se marcan como opcionales al crear el perfil. Al aplicar, `ApplyWithReport` separa huesos ausentes obligatorios, huesos opcionales ausentes y huesos humanoides extra del modelo, y la ventana muestra el resumen en el estado.
- Archivos: `YoinkProfile.cs`, `YoinkWindow.xaml/.cs`, `Loc.cs`, `LocJa.cs`.
- Comprobación: cumplida. Pruebas `profile-version-optional`, `profile-legacy-no-version` (versión 1 y 36/36 parejas), `profile-too-new`, `profile-missing-bone` (aviso del hueso ausente y de un opcional, 34/36 parejas aplicadas) y `profile-extra-bone` (Huesos extra detectados). UI no vista en pantalla.

### 15. Historial A/B del target (implementada en parte)
- Objetivo: comparar el target original con el target con animaciones añadidas.
- Cambios: botón "A/B" que recorre la lista del target entre todas, solo originales y solo añadidas, manteniendo una selección equivalente por nombre; no cambia el mapeo. El visor dividido del target (original frente a añadida) no se implementó porque era opcional.
- Archivos: `YoinkWindow.xaml/.cs`, `Loc.cs`, `LocJa.cs`.
- Comprobación: el filtro y la selección equivalente no se probaron en pantalla; no se añadieron pruebas automáticas porque el cambio es solo de interfaz. `--retarget-test` sigue pasando.

## Fase D — Calidad de vida (implementada)

Todas las ideas de esta fase están implementadas: compilan en Release sin errores, pasan `--retarget-test` y los textos nuevos tienen paridad ES/EN/JA. La interfaz nueva no se vio en pantalla.

### 16. Arrastrar y soltar animación del source al target (implementada)
- Objetivo: añadir una animación del source soltándola sobre la tarjeta del target o sobre la lista del target.
- Cambios: arrastrar desde la lista del source inicia `DoDragDrop` con el formato propio `Chowme.Yoink.SourceAnimation` (índice de la animación); la tarjeta del target y la lista del target aceptan la soltada y llaman a `AddTakes`. La tarjeta sigue aceptando archivos de modelo y el soltado de archivos no cambió. El arrastre solo se inicia con target y source cargados y un botón izquierdo pulsado que supera el umbral del sistema.
- Archivos: `YoinkWindow.xaml/.cs`.
- Comprobación: no se probó en pantalla; no se añadieron pruebas automáticas porque el cambio es solo de interfaz. `--retarget-test` sigue pasando.

### 17. Avisos de mapeo y candidatos sugeridos (implementada)
- Objetivo: señalar los huesos sin pareja y proponer huesos parecidos.
- Cambios: las filas con un lado cargado sin asignar se pintan con un fondo rojo suave y un texto de ayuda muestra el número de huesos sin pareja en target y source. En las filas sin pareja, el desplegable coloca primero los candidatos con nombre parecido: helper `BoneNameSuggestion` (distancia de edición entre los alias del hueso y cualquier parte del nombre del nodo, sin mayúsculas ni separadores; cada alias admite hasta 2 errores según su longitud para que los alias cortos no coincidan con nombres sin relación); los mapeos completos mantienen el orden original de nodos.
- Archivos: `BoneNameSuggestion.cs`, `Humanoid.cs` (`AliasesFor`), `YoinkWindow.xaml/.cs`, `Loc.cs`, `LocJa.cs`.
- Comprobación: cumplida en parte. Pruebas `bone-suggestion-order` (mano derecha e izquierda primero, `pelvis` y `DEF-hand.L` a distancia 0) y `bone-suggestion-neutral` (un mapeo sin parecido no cambia el orden). El aspecto de las filas y de los desplegables no se vio en pantalla.

### 18. Atajos de teclado y filtro en las listas (implementada)
- Objetivo: agilizar el trabajo repetido.
- Cambios: Ctrl+Z deshace el último cambio de mapeo o añadido con una pila de hasta 50 estados (mapa target, mapa source, añadidas con sus ajustes y selección); la pila se vacía al cargar otro modelo. Enter en la lista del source añade la animación seleccionada; Supr en la lista del target retira la añadida seleccionada; cada lista tiene un campo de filtro por nombre que conserva la selección cuando sigue visible. Escape ya no cierra la ventana si el foco está en un campo de texto o un desplegable, para que la búsqueda de huesos conserve Escape y Enter. Ctrl+Z no actúa si el foco está en un campo de texto.
- Archivos: `YoinkWindow.xaml/.cs`, `Loc.cs`, `LocJa.cs`.
- Comprobación: no se probó en pantalla; no se añadieron pruebas automáticas porque el cambio es solo de interfaz. `--retarget-test` sigue pasando.

## Mejoras extra de comodidad (implementadas)

Pedidas después de la Fase D. Compilan en Release sin errores, pasan `--retarget-test` y los textos nuevos tienen paridad ES/EN/JA. La interfaz no se vio en pantalla.

- **Reordenar y duplicar añadidas**: botones "Subir" y "Bajar" mueven la añadida seleccionada en la lista (el orden es también el orden de exportación); "Duplicar" crea una copia con sus ajustes y un nombre único (`<nombre> copia`). Ambas acciones se pueden deshacer con Ctrl+Z.
- **Aplicar ajustes a todas**: copia velocidad, recorte, bucle, repeticiones, desplazamiento de tiempo y desplazamiento de raíz de la añadida seleccionada a las demás animaciones retargetadas (las de pose o mezcla no se tocan porque no tienen animación de origen).
- **Aviso al cerrar sin exportar**: al cerrar Yoink con animaciones añadidas sin exportar se pide confirmación. El aviso desaparece tras exportar todas las añadidas con el rango completo (modo todas o solo añadidas, sin fotograma inicial ni final); exportar solo la seleccionada o un rango parcial mantiene el aviso.
- **Vista del mapeo**: botones "Limpiar target" y "Limpiar source" para quitar solo un lado del mapeo (con Ctrl+Z), y casilla "Ocultar dedos sin pareja" para esconder las filas de huesos opcionales sin hueso asignado en ningún modelo cargado.
- **Tarjeta de mapeo plegable**: botón "Contraer"/"Expandir" en la cabecera de la tarjeta de mapeo que oculta el cuerpo (perfiles, avisos y filas de huesos). El mapeo se conserva y el botón AutoMap sigue visible.
- **Más atajos**: Ctrl+D duplica la añadida seleccionada, F2 la renombra, Alt+Arriba / Alt+Abajo la mueven en la lista y Ctrl+S guarda el perfil de mapeo. No actúan cuando el foco está en un campo de texto o un desplegable.
- **Reordenar añadidas arrastrando**: arrastrar una añadida dentro de la lista del target la coloca en la posición de la fila donde se suelta (sobre una original va al principio; en el hueco vacío, al final). Deshacer con Ctrl+Z sigue funcionando.
- **Restablecer ajustes**: botón "Restablecer" que devuelve la añadida seleccionada a velocidad 1, sin recorte, sin bucle, sin repeticiones extra y sin desplazamiento. Solo está activo en animaciones retargetadas (no en pose o mezcla).
- **Exportar solo esta**: botón junto a Exportar que escribe solo la añadida seleccionada con el formato, los FPS y el rango actuales; el nombre sugerido es `<modelo>_<animación>.<ext>`.
- **Marca de cambio en la lista**: las añadidas con cambios sin exportar llevan "●" delante en la lista; el aviso al cerrar cuenta solo las que faltan por exportar. Exportar una añadida o todas las añadidas con el rango completo quita la marca.
- **Tooltip de origen**: al pasar el ratón por una añadida se muestra de qué animación del source viene y su duración original, o que se creó en Yoink (pose o mezcla).
- **Ayuda de atajos (F1)**: ventana con la lista de atajos de teclado y de gestos de arrastrar y soltar.
- **Botón de Yoink**: el subtítulo del botón lateral ahora dice "Transfer humanoid animations" en ES y EN.
- **Opciones de exportación recordadas**: Yoink guarda en `settings.json` el último formato (FBX/GLB/VRM), los FPS (30/60), el modo de exportación y la casilla "Un archivo por animación"; al abrir de nuevo Yoink se aplican esos valores.
- **Exportar sin preguntar**: casilla "Sin preguntar archivo ni carpeta" en la tarjeta de exportación (se guarda en `settings.json` como `YoinkExportNoPrompt`). Con la casilla marcada, Exportar, Exportar solo esta y Exportar al cerrar escriben directamente en la última carpeta de exportación usada (`YoinkExportDirectory`); si no hay, usan la carpeta del modelo target (después `LastDirectory` y, por último, Documentos). El nombre sugerido es `<modelo>_retarget.<ext>` o `<modelo>_<animación>.<ext>` para solo esta; en modo lote se usa esa carpeta como destino. Los diálogos, cuando se muestran, también empiezan en esa carpeta, y cada exportación correcta guarda la carpeta usada.
- **Exportar al cerrar la sesión**: si hay añadidas sin exportar, el aviso de cierre ofrece tres opciones: Sí (exportar todas las añadidas con el formato, FPS, rango y casilla de lote actuales, y después cerrar), No (cerrar sin exportar) o Cancelar (seguir en Yoink). Si se cancela el diálogo de archivo o falla la exportación, la ventana sigue abierta. El aviso anterior de "cerrar de todos modos" se sustituye por este.
- **Atajos personalizables**: archivo JSON junto a la configuración (`%APPDATA%\Chowme\yoink-shortcuts.json`) con los atajos de Yoink: `Undo`, `SaveProfile`, `Duplicate`, `Rename`, `MoveUp`, `MoveDown`, `Remove`, `Help` y `Close`. Si el archivo no existe se crea con los valores por defecto actuales (Ctrl+Z, Ctrl+S, Ctrl+D, F2, Alt+Up, Alt+Down, Delete, F1, Escape). Una cadena vacía o `none` desactiva la acción; las entradas no válidas o con conflicto usan el valor por defecto. El ayudante `YoinkShortcuts` lee, valida y escribe el archivo; la ayuda F1 muestra los atajos activos, la ruta del archivo y un aviso si hay entradas no válidas. Ya no hay teclas fijas en la ventana: `Delete` ahora también funciona con el foco fuera de la lista del target (salvo en campos de texto y desplegables).

Archivos: `YoinkWindow.xaml/.cs`, `Loc.cs`, `LocJa.cs`.

## Definición de terminado (para cada idea)

1. Compila en Release sin errores: `dotnet build src/Chowme/Chowme.csproj -c Release -v q`.
2. Las pruebas de retargeting pasan: `dotnet run --project tests/Chowme.Tests -c Release -- --retarget-test`.
3. Textos nuevos en ES/EN/JA con la misma cantidad de claves.
4. Instalación del usuario regenerada: publicar, compilar instalador e instalar en silencio.
5. Informar en español: Implementado / Comprobado / No comprobado, e indicar que la interfaz no se vio en pantalla si no se revisó visualmente.

## Fase E — Más ideas (implementada)

Pedidas después de la Fase 6. Compilan en Release sin errores, pasan `--retarget-test` y los textos nuevos tienen paridad ES/EN/JA (1232 claves por idioma). La interfaz no se vio en pantalla.

- **Comprobar y cerrar el bucle**: botones "Bucle" y "Cerrar bucle" en la tarjeta de animaciones del target. "Bucle" compara el primer y el último fotograma de la animación seleccionada con `LoopCloser.Check` (nodos, giro medio y máximo, posición media y máxima) y dice si cierra; "Cerrar bucle" añade con `LoopCloser.CloseLoop` una copia con el último key igual al primero (nombre "Bucle cerrado", deshacible con Ctrl+Z).
- **Unir con fundido**: campo "Fundido (s)" y botón "Unir" junto a Mezclar/Comparar. Usa las animaciones A y B y añade una animación nueva con `AnimationComposer.JoinWithCrossfade` (A, después B, con cruce de la duración indicada). Con fundido 0 equivale a concatenar.
- **Varios orígenes (target + múltiples sources)**: botón "Añadir origen…" con selección múltiple y soltar varios archivos en la tarjeta de source. Cada origen guarda su escena, su mapeo de huesos y su puntuación de forma. La lista de orígenes (con ● en el activo) cambia el origen activo para el mapeo y la vista previa; "Quitar origen" elimina el origen y las animaciones añadidas que salieron de él. La lista de animaciones del source reúne las de todos los orígenes (con el nombre del archivo si hay más de uno); añadir, probar, arrastrar y los tooltips usan el origen de cada animación. La vista previa lateral muestra el modelo del origen de la animación probada o añadida seleccionada. Soltar varios archivos en la tarjeta de target carga el primero como target y el resto como orígenes. La exportación en lote (`Un archivo por animación`) usa el perfil de exportación activo para todas las animaciones añadidas de cualquier origen.
- **Hoja 360° y vídeo**: botones nuevos en la barra de herramientas principal (ver `docs/game-dev-mejoras.md`, Fase 6).

## Fase F — Blend y modo Transform (editar la pose con IK / FK)

- **Blend**: la fila con las listas A y B, el campo Factor y el botón "Mezclar" crea una animación nueva en la que el factor 0 da A, 1 da B y los valores intermedios mezclan ambas pose a pose. La mezcla se añade a la lista del target (nombre "Mezcla") y se puede renombrar, exportar o editar con Transform.
- **Modo Transform**: botón "Transform" en la tarjeta de animaciones del target (junto a la lista de animaciones). Pausa la animación y dibuja manijas (esferas azules con líneas de hueso) en los huesos humanoides mapeados del target, en la vista previa del target. Al pasar el ratón por una manija se ilumina; al pulsarla queda amarilla y se arrastra con el botón izquierdo. Arrastrar en el vacío sigue girando la cámara y el botón derecho desplaza la vista.
- **IK** (botón "IK" activado): al arrastrar una manija, los dos huesos de la cadena más cercanos (por ejemplo antebrazo y brazo para la mano, o pantorrilla y muslo para el pie) giran para llevar el hueso arrastrado hasta el ratón. En las caderas, que no tienen cadena, IK mueve el hueso en el espacio. El solucionador es CCD (hasta 12 iteraciones).
- **FK** (botón "FK"): al arrastrar una manija, solo gira ese hueso (y lo que cuelga de él) para que el miembro apunte al ratón; el resto de la cadena no se mueve. En huesos sin hijos se usa la dirección padre → hueso como extremo del miembro.
- **Cómo se guarda la edición**: la rotación (y en su caso la traslación) se aplica a todas las claves de los huesos tocados de la animación seleccionada, así que el resultado se previsualiza, se mezcla y se exporta como cualquier otra animación. La pose de referencia es la del instante actual de la línea de tiempo; parar en otro fotograma y arrastrar de nuevo afina otras zonas. Para mover las caderas con IK hay que usar la manija de las caderas con IK (traslación).
- **Deshacer**: cada arrastre que cambia la animación guarda una copia profunda antes de editar (Ctrl+Z restaura las animaciones originales o añadidas). Tras editar una animación añadida queda marcada como pendiente de exportar.
- **Pruebas**: `pose-fk`, `pose-ik`, `pose-ik-ref-time`, `pose-ik-chain-empty`, `pose-ik-translate` y `animation-clone` en `--retarget-test`. La interfaz no se vio en pantalla.

## Fase G — Modo "Animation Editing" y ventana de Engine export

- **Dos modos en Yoink**: arriba de la columna izquierda hay dos botones, "Configurar" y "Animation Editing". "Configurar" muestra lo de siempre: target, source, mapeo de huesos y animaciones del source. "Animation Editing" oculta esas tarjetas y deja la lista de animaciones del target (sin los botones de gestión) más la tarjeta de herramientas. Salir del modo desactiva Transform.
- **Herramientas de Animation Editing**: Transform con la herramienta de manijas (IK, FK, Mover, Escalar), la mezcla A + B con Factor y "Mezclar", "Comparar", "Unir" con fundido, "Bucle", "Cerrar bucle" y "Pose fija". Todo lo que antes estaba mezclado con la lista del target vive ahora en esta tarjeta.
- **Mover y Escalar**: dos herramientas nuevas para las manijas. Mover traslada el hueso en el espacio del mundo (rotación intacta). Escalar multiplica la escala del hueso por la relación entre la distancia hueso-ratón y la distancia hueso-extremo del miembro (límite 0,05–20). Ambas se guardan en las claves de la animación como IK y FK. Pruebas: `pose-move` y `pose-scale`.
- **Ventana "Exportar"** (`EngineExportWindow`): todo el bloque de exportación sale de Yoink a su propia ventana: modo (todas / solo añadidas / solo la seleccionada), formato, FPS, fotograma inicial y final, "Un archivo por animación", "Sin preguntar archivo ni carpeta", el estado de la exportación y los botones "Exportar…" y "Exportar solo esta". Debajo está la sección "Exportación para motores" (perfiles, ejes, escala, frente, nombres, texturas, LODs, prefijos, pesos, normales, colliders y root motion). En Yoink solo queda un botón "Exportar…" que abre la ventana. Cada cambio se guarda al instante en los ajustes; al elegir un perfil se aplican también su formato y FPS. La exportación se ejecuta en Yoink, que muestra el estado en la ventana. La ventana se cierra con Escape o con el botón Cerrar.
- La interfaz nueva no se vio en pantalla.

## Fase H — Editor de animaciones estilo UMotion (H1, H2, H3, H4, H5 y H6 implementadas)

Referencia: UMotion Pro 1.29p04 (`G:\UnityProjects\ZAID\Assets\UMotionEditor\Manual`). El código de UMotion está compilado en DLL; las ideas salen del manual HTML y del proyecto de ejemplo `PlayerAnimationUmotion.asset` (3 clips, 40 huesos, 4 IK de 2 huesos, sin capas ni eventos). El import y el retargeting actuales se quedan como están.

### Decisiones del usuario
- **Ventana propia "Animation Editor"**: se abre desde Yoink y contiene lista de propiedades, línea de tiempo (Dopesheet), curvas, vista previa y herramientas de pose.
- **Curvas editables con tangentes**: claves por propiedad y canal, movibles en tiempo y valor; tangentes Auto, Libre, Lineal, Constante y Peso; copiar/pegar/insertar/invertir/recortar; claves maestras; ojo para mostrar/ocultar canales.
- **Modos de rotación**: Euler, Cuaternión y Cuaternión progresivo (curva de progresión de la velocidad del giro, siempre por el camino corto).
- **Pose y claves**: Auto-key (Off / Update / Generate) en el fotograma actual, huesos modificados en rojo, pose de referencia; copiar/pegar pose y espejo; campos numéricos por eje con bloqueo; IK configurable (longitud de cadena, plano, pole target, mezcla FK/IK, IK pinning); biblioteca de poses guardadas.
- **Keying**: se pasa a claves en el fotograma actual con Auto-key (como UMotion). Editar todas las claves del hueso queda como herramienta opcional.
- **Exportación**: las dos opciones con una casilla: tangentes reales (FBX con tangentes y GLB CUBICSPLINE) o bake lineal a 30/60 fps como ahora.
- **Ajustes de clip**: FPS por clip y bucle (rango de reproducción y bucle de la vista previa). Sin eventos de animación por ahora.

### Pendientes por hacer (acordado)
- **Capas override y additive con peso y mute** (como UMotion Pro): pospuestas, no se descartan. Requieren pesos por capa, mute y mezcla aditiva/override sobre la animación base.
- Eventos de animación (marcadores con nombre).
- Pole target avanzado y grupos musculares.

### Orden de trabajo propuesto
1. **H1 — Modelo de curvas (implementada)**: claves con modo de interpolación (Escalón, Lineal, Cúbica) y tangentes (entrada/salida, peso); evaluador común para vista previa, retargeting y exportación; rotación por hueso en modo Euler, Cuaternión o Cuaternión progresivo. Ver detalle al final de esta fase.
2. **H2 — Ventana "Animation Editor" (implementada)**: lista de propiedades y canales, regla de tiempo por fotogramas, cursor de fotograma, selección y edición de claves en el Dopesheet. Ver detalle al final de esta fase.
3. **H3 — Vista de curvas y tangentes (implementada)**: dibujo de curvas por canal, arrastre de claves en valor, manijas de tangente y menú de tangentes (Auto, Libre, Lineal, Constante, Escalón, Peso) más vista previa 3D en directo. Ver detalle al final de esta fase.
4. **H4 — Pose y Auto-key (implementada)**: pose en el fotograma actual, Auto-key Off/Update/Generate, huesos modificados en rojo, pose de referencia, copiar/pegar pose y espejo. Ver detalle al final de esta fase.
5. **H5 — Herramientas de pose (implementada)**: campos numéricos con bloqueo de ejes, IK configurable (cadena, plano, pole target, mezcla FK/IK, IK pinning) y biblioteca de poses. Ver detalle al final de esta fase.
6. **H6 — Exportación y clips (implementada)**: casilla de tangentes reales frente a bake, FPS por clip y bucle; pruebas de regresión de retargeting y exportación. Ver detalle al final de esta fase.

### H1 implementada — modelo de curvas y evaluador común
- **Datos** (`SceneData.cs`): `KeyInterpolation` (Linear, Step, Cubic) y `RotationMode` (Quaternion, Euler, ProgressiveQuaternion). `VectorKeyData`, `ScalarKeyData` y `MorphKeyData` llevan `Interpolation`, `InTangent`, `OutTangent`, `InWeight` y `OutWeight` (tangentes en unidades de valor por tick; el peso multiplica la tangente). `QuaternionKeyData` lleva `Interpolation`. `AnimationChannelData` lleva `RotationMode`, `EulerKeys` (grados X, Y, Z) y `ProgressionKeys` (curva de progresión en grados). Todo tiene valores por defecto lineales, así que los datos existentes no cambian.
- **Evaluador común** (`AnimationSampler.cs`): `SampleVector`, `SampleProgression`, `SampleMorph`, `SampleRotation(channel, tiempo)` y `FromEuler`/`ToEuler` (orden Z, X, Y). El cuaternión progresivo reparte el tramo entre dos claves según la curva de progresión (permite sobreimpulso). `RequiresBake` detecta animaciones que las claves lineales no pueden representar.
- **Usuarios del evaluador**: vista previa (`SceneAnimator`), retargeting, ajuste de tiempo y remuestreo (`AnimationRetargeter`, que ahora también remuestrea morphs), pose fija/mezcla/unión (`AnimationComposer`), comparador (`AnimationComparer`), edición de pose (`PoseEditor`; una edición sobre canales Euler escribe de vuelta `EulerKeys`), exportación (`SceneExporter` hornea con el mismo evaluador si hace falta) y división de root motion (conserva interpolación y tangentes de los ejes que quedan).
- **Copias**: `AnimationCloner.CloneKey`/`CloneChannel` copian todos los campos nuevos; `SceneCloner` y el clonado de Yoink lo reutilizan.
- **Pruebas nuevas** en `--retarget-test`: `curve-step-cubic`, `curve-tangent-weight`, `curve-morph`, `curve-bake-evaluator`, `rotation-euler`, `rotation-progressive`, `sampler-preview` y `curves-export-bake`. Todas pasan; la interfaz no cambia en esta fase.

### H2 implementada — ventana Animation Editor y Dopesheet
- **Sesión de edición** (`AnimationEditSession.cs`): trabaja sobre una copia de la animación. Expone filas de propiedades (un hueso y Posición, Rotación o Escala por fila, con sus fotogramas), cursor de fotograma, selección de claves, y las operaciones Añadir clave en el fotograma actual (con el valor muestreado del evaluador común; en curvas cúbicas inserta clave cúbica con tangente numérica), Eliminar, Mover en fotogramas (con límites del clip y fusión si cae sobre otra clave), Copiar y Pegar en el cursor, todo con Deshacer y Rehacer. En modo Euler edita `EulerKeys`; en rotación normal edita cuaterniones; en modo progresivo mueve también la curva de progresión.
- **Ventana `AnimationEditorWindow`** (se abre desde el botón "Editor de animación…" del modo Animation Editing de Yoink): barra con nombre, FPS y fotogramas, campo de fotograma, botones de añadir, eliminar, copiar, pegar, deshacer y rehacer; lista de propiedades a la izquierda y Dopesheet a la derecha con regla de segundos:fotogramas, líneas de rejilla, cursor verde y claves en rombo (amarillo si están seleccionadas).
- **Dopesheet** (`Controls/DopesheetView.cs`): clic en la regla o arrastre para mover el cursor; clic en una clave para seleccionarla, Ctrl+clic para añadir o quitar de la selección, arrastre para cambiar el fotograma; menú contextual (clic derecho) para añadir, eliminar, copiar y pegar; teclado: flechas para el cursor, Inicio/Fin, Supr, Ctrl+C, Ctrl+V, Ctrl+Z, Ctrl+Y y Escape.
- **Integración con Yoink**: al cerrar con cambios, la animación editada sustituye a la seleccionada (original o take añadido, que queda marcado para exportar) con una entrada de Deshacer en Yoink.
- **Pruebas nuevas** en `--retarget-test`: `editor-rows`, `editor-add-key`, `editor-move-key`, `editor-move-clamp`, `editor-copy-paste`, `editor-undo-redo`, `editor-delete-key`, `editor-euler-key`, `editor-add-cubic-key` y `editor-clone-curves`. La ventana no tiene todavía curvas ni vista previa 3D: llegan en H3.

### H3 implementada — curvas, tangentes y vista previa 3D en directo
- **Datos** (`SceneData.cs`): `AutoTangent` y `WeightedTangent` en claves de vector, escalar y morph. `CurveTangentMode` (Auto, Free, Linear, Step, Weight) se deriva de la interpolación y esos dos indicadores, sin cambiar el comportamiento de los datos existentes. Las copias (`AnimationCloner`) conservan los campos nuevos.
- **Evaluador** (`AnimationSampler.cs`): tangente automática tipo Catmull-Rom por eje (plana en los extremos) cuando `AutoTangent` está activo; el peso de entrada/salida multiplica la tangente en cualquier modo cúbico. `AutoTangent(keys, índice)` es público para el editor; `RequiresBake` detecta también claves Auto y Peso.
- **Editor** (`AnimationEditSession.cs`): `GetCurveKeys`, `GetTangentMode`, `SetTangentMode` (Auto, Libre, Lineal, Constante, Peso; al pasar de Auto/Lineal/Constante a Libre o Peso se inicializan las tangentes con la pendiente automática; Auto y Libre reinician pesos a 1), `SetKeyTangent` por eje (arrastre de manijas; pasa a Libre si hace falta), `SetKeyWeight` (0 a 1; pasa a modo Peso), `SetKeyValue` por eje (arrastre vertical de la clave). Todo con Deshacer/Rehacer. En filas de rotación en cuaternión no hay curva editable; en Euler se editan las claves Euler.
- **Vista de curvas** (`Controls/CurveView.cs`): curva de la propiedad y eje elegidos, rejilla de valores y segundos, cursor, claves seleccionables, arrastre vertical del valor de la clave y manijas de tangente de entrada (turquesa) y salida (naranja) para claves cúbicas manuales; menú contextual con los cinco tipos de tangente.
- **Ventana** (`AnimationEditorWindow`): selector de propiedad y eje, botones Auto / Libre / Lineal / Constante / Peso, campos de peso de entrada y salida, y un panel de vista previa 3D a la derecha con su propio visor que aplica la animación editada en el fotograma actual tras cada cambio de clave, tangente, valor, deshacer o cursor. La ventana de Yoink y el editor modifican copias distintas: Yoink aplica el resultado al cerrar.
- **Pruebas nuevas** en `--retarget-test`: `curves-auto-tangent`, `curves-tangent-modes`, `curves-weight`, `curves-value-edit`, `curves-euler-row` y `curves-clone-flags`.

### H4 implementada — pose, Auto-key, referencia y copiar/pegar/espejo
- **Pose de trabajo y de referencia** (`AnimationEditSession`, `PoseData.cs`): la sesión evalúa la pose local de todos los huesos en el fotograma actual con el evaluador común (posición, rotación y escala; en canales Euler y cuaternión). `RotateBone`, `MoveBone` y `ScaleBone` modifican la pose de trabajo. `ModifiedBones` / `IsBoneModified` comparan la pose de trabajo con la referencia; `SetReferencePose` fija la referencia en la pose actual (deja de marcar huesos) y `ResetPose` recarga ambas desde la animación. La referencia y la pose de trabajo se reinician al cambiar de fotograma, al deshacer/rehacer y tras editar claves.
- **Auto-key** (`AutoKeyMode` Off, Update, Generate): Off no escribe claves (la pose queda pendiente y se ve en la vista previa); Update solo escribe si ya existe una clave en el fotograma actual para esa propiedad; Generate crea el canal y la clave si hace falta y actualiza el valor si la clave ya existe. Las claves existentes conservan interpolación, tangentes y pesos; las nuevas son lineales. En rotación Euler se escribe en `EulerKeys` (grados); en cuaternión y cuaternión progresivo, en `RotationKeys` (y se añade una clave de progresión si faltaba).
- **Copiar, pegar y espejo**: `CapturePose` copia la pose local de todos los huesos; `PastePose(pose, mirror)` la aplica como diferencial respecto a la pose actual y auto-keyea las propiedades cambiadas; `MirrorPose` intercambia huesos por nombre (`Left`/`Right`, `_L`/`_R`, `.L`/`.R`, `-L`/`-R`, ` L`/` R`) y refleja cada hueso en X (posición X negada, rotación `(x, -y, -z, w)`); los huesos sin pareja se reflejan en su sitio.
- **Vista previa**: `BuildPreviewAnimation` devuelve la animación con la pose de trabajo aplicada en el fotograma actual cuando difiere de la animación (para Auto-key Off o Update sin clave), así la vista previa 3D muestra también la pose pendiente.
- **Ventana** (`AnimationEditorWindow`): barra de pose con selector de Auto-key, hueso activo (la fila de propiedad seleccionada), campos X/Y/Z de rotación y desplazamiento local con botones Rotar y Mover, botones Fijar referencia, Reiniciar pose, Copiar pose, Pegar pose y Espejo. Los huesos modificados se pintan en rojo en la lista de propiedades y como manijas de hueso rojas en la vista previa (nuevo parámetro `modified` en `Renderer.SetPoseHandles` y `SetPoseModified`).
- **Pruebas nuevas** en `--retarget-test`: `pose-autokey-generate`, `pose-autokey-modes` y `pose-copy-paste-mirror`.
- **Limitación actual**: la pose se edita con campos numéricos y botones (aún no hay arrastre directo de huesos en la vista previa del Animation Editor); el espejo es por nombre y reflexión en X local, sin corrección de ejes por hueso.

### H5 implementada — bloqueo de ejes, IK configurable y biblioteca de poses
- **Bloqueo de ejes** (`AnimationEditSession`): `SetAxisLock` / `IsAxisLocked` por propiedad (Posición, Rotación, Escala) y eje X/Y/Z. `RotateBone` anula los ejes bloqueados del delta en Euler, `MoveBone` anula los componentes bloqueados, `ScaleBone` deja factor 1 en los ejes bloqueados y `PastePose` conserva en el hueso destino los componentes bloqueados (posición, Euler o escala). El IK también respeta los ejes de rotación bloqueados. Los bloqueos son estado de la sesión y no se escriben en el archivo.
- **IK configurable** (`AnimationEditSession`): `IkChainLength` (1 a 4 huesos padre; el hueso final no gira), `IkPlane` (XY, XZ, YZ; pista de flexión +Y, +Z o (0,1,1)), `IkPoleNode` (índice de hueso que fija el codo o rodilla; anula el plano), `IkBlend` (0 = solo FK, 1 = IK completo, valores intermedios mezclan cada rotación local con slerp) e `IkPinning` (mantiene el hueso final en un punto fijo del mundo; `PinIk` captura la posición actual, `UnpinIk` y `ClearIkPins` lo borran, y `TryGetIkPin` lo consulta). `SolveIk(endNode, targetWorld)` usa la solución analítica de dos huesos cuando la cadena tiene 2 huesos (con pole target o plano de flexión) y CCD (16 iteraciones) para 1, 3 o 4 huesos; escribe claves de rotación en la cadena según Auto-key con una sola entrada de Deshacer. `TryGetWorkingWorldPosition` devuelve la posición mundial de un hueso con la pose de trabajo. Con IK pinning activo, el primer `SolveIk` sin pin guarda el objetivo pedido como pin y los siguientes usan ese pin aunque cambie el objetivo o se muevan huesos padre.
- **Biblioteca de poses** (`PoseLibrary.cs` + `AppSettings.YoinkPoseLibraryPath` = `%APPDATA%\Chowme\yoink-poses.json`): `SavePose(nombre, pose)` crea o actualiza (sin distinguir mayúsculas), `Remove(nombre)`, `Find(nombre)`, `Load` y `Save`. Guarda por hueso posición, rotación y escala como arrays; un archivo roto o ausente deja la biblioteca vacía sin bloquear el editor.
- **Ventana** (`AnimationEditorWindow`): seis botones X/Y/Z junto a los campos de rotar y mover para bloquear ejes; dos desplegables IK y Poses para no recargar la barra (por defecto ocultos). El panel IK tiene cadena, plano, polo, mezcla, botón Fijar (IK pinning), objetivo mundial X/Y/Z y Aplicar IK sobre el hueso activo. El panel Poses tiene nombre, Guardar, lista de poses, Cargar y Borrar. Al abrir IK, el objetivo se rellena con la posición mundial actual del hueso activo.
- **Pruebas nuevas** en `--retarget-test`: `pose-axis-locks`, `ik-solve-plane-pole`, `ik-chain-blend-locks`, `ik-pinning` y `pose-library-save-load`.
- **Limitaciones actuales**: el objetivo IK es numérico (no hay tirador en la vista previa 3D); la cadena CCD puede quedarse en una pose recta sin doblar cuando el objetivo cae sobre la línea de la cadena; los bloqueos de rotación se aplican por componentes Euler y el polo no se interpola entre fotogramas. La interfaz no se vio en pantalla.

### H6 implementada — tangentes reales, FPS por clip y bucle
- **Ajustes de clip** (`AnimationData.Fps`, `AnimationData.Loop`; se copian en `AnimationCloner` y `SceneCloner`): `Fps = 0` usa `TicksPerSecond` redondeado (30 si es menor que 1). La sesión del editor (`AnimationEditSession.SetClipFps`, `Fps`, `LastFrame`, `Loop`) cambia el FPS del clip manteniendo la posición de tiempo actual y las claves en segundos (los números de fotograma y la rejilla se recalculan); `Loop` marca el bucle de la vista previa. La ventana del editor añade en la barra superior un campo FPS y una casilla Bucle; la vista previa usa `_session.Loop` en lugar del bucle fijo anterior. `HasChanges` se marca al cambiar estos ajustes para que Yoink aplique el resultado al cerrar.
- **Casilla de tangentes reales** (`ExportOptions.RealTangents`, guardada en `AppSettings.ExportRealTangents` y en los perfiles de exportación mediante `ExportOptionValues`/`ExportSettingsAdapter`): en la ventana Exportar, junto a las casillas de archivo. En Yoink, con tangentes reales no se remuestrea a lineal: sin rango (inicio y fin en 0) `BakeForExport` deja las animaciones originales; con rango, `AnimationCurveExport.Trim` recorta las curvas a los fotogramas elegidos conservando claves, interpolación y tangentes, y añade claves de borde con el valor y la tangente exactos de la curva original (las curvas Hermite, lineales y constantes mantienen su forma). Después `SceneExporter` llama a `AnimationCurveExport.Prepare(animations, realTangents)`. Sin la casilla se hornea en lineal a los FPS elegidos como antes.
- **Preparación de curvas** (`AnimationCurveExport.cs`): con tangentes reales solo se hornea lo que las curvas no pueden representar: rotación en modo Euler o cuaternión progresivo (se sustituye solo el canal de rotación por claves lineales al FPS del clip), canales de vector que mezclan Constante con otro modo, claves de rotación cúbicas o mezcladas y morphs no lineales (estos dos últimos recaen a bake lineal de toda la animación). `VectorTangents` calcula tangentes de entrada y salida por eje en unidades por segundo (tangentes automáticas Catmull-Rom, pesos, o pendiente de los tramos lineales).
- **GLB** (`GlbExporter`): los canales de traslación y escala escriben `STEP` si todas las claves son Constante, `CUBICSPLINE` si hay claves cúbicas (salida con tangente de entrada, valor y tangente de salida por clave; los tramos lineales dentro de un canal cúbico usan tangentes iguales a su pendiente) o `LINEAR`; la rotación escribe `STEP` o `LINEAR`.
- **FBX** (`FbxExporter`): las curvas de traslación y escala con claves cúbicas escriben `KeyAttrFlags` cúbico (24584) por clave y `KeyAttrDataFloat` con pendientes de salida/entrada por segundo y pesos 1; las lineales o constantes mantienen la bandera única (24836 o 24834). Las curvas de rotación siguen siendo lineales (o constantes si todas las claves son Constante); los morphs siguen siendo lineales muestreados.
- **Pruebas nuevas** en `--retarget-test`: `clip-fps-loop`, `export-real-tangents-glb`, `export-real-tangents-fbx` y `export-real-tangents-fallback`. La suite completa de retargeting y exportación (`glb-*`, `fbx-*`, `export-*`, `retarget-*`) sigue pasando.
- **Limitaciones actuales**: con tangentes reales el rango de fotogramas recorta las curvas, pero no se aplica el FPS global de exportación (las claves conservan sus tiempos originales en segundos; el FPS del clip solo se usa al hornear rotación Euler/progresiva); el FPS por clip no se escribe en los archivos del modelo (solo vive en la animación editada y en el editor); el bucle solo controla la vista previa del editor; el formato FBX escribe tangentes cúbicas con la convención de banderas/datos indicada, sin verificar la importación en otros programas; la interfaz no se vio en pantalla.

### Mejoras de calidad de vida y cobertura de pruebas (H7)
- **Deshacer FPS y bucle**: `SetClipFps` y el cambio de `Loop` guardan una entrada en el historial de Deshacer. `Undo` y `Redo` recargan el FPS y el último fotograma de la animación restaurada (`SyncClipTiming`), y `RefreshAll` actualiza el campo FPS y la casilla Bucle de la barra.
- **Campos numéricos**: Intro aplica Rotar, Mover o Aplicar IK desde sus campos; Escape descarta lo escrito. Al enfocar un campo numérico se selecciona el texto. Tras perder el foco, los campos de cadena y mezcla IK se normalizan a los valores válidos de la sesión.
- **IK**: el objetivo se rellena con la posición mundial del hueso activo (o con su pin) cuando cambia la fila seleccionada y el panel IK está abierto.
- **Biblioteca de poses**: Intro en el nombre guarda la pose; doble clic en la lista aplica la pose seleccionada. Los tooltips de Rotar, Mover, Guardar y Cargar indican estos atajos.
- **Exportación**: el horneado lineal de `AnimationCurveExport` usa el FPS del clip (`AnimationData.Fps`) si está definido; si no, `TicksPerSecond`.
- **Pruebas nuevas** en `--retarget-test`: `clip-fps-loop-undo`, `pose-library-isolation`, `ik-extra`, `export-real-tangents-step-auto` y `workflow-end-to-end` (flujo completo: FPS/bucle, auto-key, IK, bloqueo de ejes, curva Auto, biblioteca de poses, pegar, deshacer/rehacer y exportación GLB/FBX con tangentes reales). La suite suma 152 comprobaciones `Check` y pasa entera.

### Tangentes reales con rango de fotogramas
- `AnimationCurveExport.Trim(anim, startFrame, endFrame, fps)` recorta la animación sin remuestrear: las claves interiores se conservan, las tangentes Auto se materializan para que el recorte no cambie la forma, y las claves de borde nuevas llevan el valor muestreado y la derivada exacta del segmento Hermite original. El recorte también cubre rotación (slerp y paso), claves Euler, progresión y morphs. Un rango completo, vacío o invertido devuelve la misma animación.
- `BakeForExport` usa `Trim` cuando las tangentes reales están activas y hay rango; `SceneExporter` escribe después CUBICSPLINE/STEP y tangentes FBX sin hornear a lineal.
- **Prueba nueva** en `--retarget-test`: `export-real-tangents-range` (recorte de 0,5 s a 1,5 s de una curva cúbica: 2 claves, tiempos 0 y 1 s, valores 4,375 y 9,375, tangentes 7,5/s y 2,5/s, punto medio 7,5; GLB CUBICSPLINE y FBX con tangentes). La suite suma 153 comprobaciones `Check`.
- **No comprobado**: la interfaz (atajos de teclado, doble clic y seguimiento del hueso activo) no se vio en pantalla.
