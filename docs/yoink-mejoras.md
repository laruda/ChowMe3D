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
