<p align="center">
  <img src="src/Chowme/Assets/logo-512.png" width="160" alt="Logotipo de Chowme 3D">
</p>

<h1 align="center">Chowme 3D</h1>

<p align="center"><strong>Tus modelos 3D, al instante.</strong><br>
Un visor de modelos 3D nativo, rápido y offline para Windows y Linux — hecho para personajes anime, recursos de juegos y archivos 3D del día a día.</p>

<p align="center"><a href="README.md">English</a> · <strong>Español</strong> · <a href="README.ja.md">日本語</a></p>

<p align="center">
  <a href="https://x.com/CruelBoxDevs">Seguir en X</a> · Hecho por <strong>Richard A. Nuñez V.</strong>
</p>

[![Chowme 3D — Tus modelos 3D al instante](docs/assets/social.png)](https://github.com/laruda/ChowMe3D)

---

## ¿Qué es Chowme 3D?

Chowme 3D es una aplicación de escritorio ligera y nativa que abre modelos 3D y los muestra como fueron hechos para verse — sin motores de juego, pestañas del navegador, configuración de proyectos ni compilación de shaders.

Suelta un archivo en la ventana y se abre. Orbita con el ratón. Cambia entre los sombreados PBR, Toon y Anime. Reproduce animaciones, inspecciona shape keys, revisa la orientación de las caras, mide distancias, compara dos modelos lado a lado, cambia la vista a Front, Back, Top o a proyección ortográfica con un clic y toma una captura. Todo corre localmente en tu ordenador, sin conexión, con aceleración por GPU mediante Direct3D 11 en Windows y Vulkan en Linux.

Soporta 21 formatos, incluyendo **FBX, GLB/glTF, VRM, PMX (MikuMikuDance), OBJ, STL, PLY, DAE, 3DS, 3MF, USD/USDZ, MD2/MD3/MD5, VRML y DirectX X**.

### La propuesta

Compraste un recurso 3D, descargaste un avatar VRM o exportaste un personaje desde Blender. Solo quieres verlo — bien, rápido y ya. Chowme 3D lo abre en un espacio limpio hecho para mirar modelos: velocidad nativa, materiales fieles, sombreado amigable con el anime, herramientas de inspección claras y cero ceremonia.

Sin navegador. Sin Electron. Sin cuenta. Sin subidas. Sin archivo de proyecto. Sin esperar a que compilen los shaders. Solo tu modelo, en tu pantalla, como se debe ver.

## Por qué existe Chowme 3D

Busqué en internet un visor 3D que hiciera lo que yo realmente quería y necesitaba — y nunca encontré uno.

Quería abrir modelos anime sin pasar por aros, ajustes extra ni flujos incómodos. Quería previsualizar animaciones de recursos que había comprado sin importarlos a Unity, configurar shaders y esperar compilaciones. También quería una mirada clara y confiable de un modelo para saber cómo se vería de verdad y detectar si estaba bien construido.

Muchas herramientas no garantizaban cómo se verían mis modelos, escondían todo bajo la configuración de un motor o no estaban hechas para el tipo de archivos que uso a diario. Así que construí la herramienta que siempre necesité. Chowme 3D es ese visor — y ahora está aquí.

## Novedades de la 1.2

- **Transferencia de animaciones (Yoink)**: copia animaciones humanoides de un modelo a otro. Mapea huesos por nombre o por la forma del esqueleto, guarda y reutiliza perfiles de mapeo, y compara origen y destino lado a lado con reproducción sincronizada.
- **Vista previa**: reproduce, pausa y prueba cada animación del origen en el destino antes de añadirla. Muestra origen y destino lado a lado, u oculta el origen, con las dos vistas reproduciéndose al mismo tiempo. Renombra, quita, duplica y reordena las animaciones añadidas.
- **Exportación**: FBX, GLB y VRM conservando shape keys, rango de fotogramas y remuestreo a 30/60 fps, un archivo por animación, separación de root motion, LODs, colliders, texturas empaquetadas y perfiles para Unity, Unreal y Godot.
- **Los modelos PMX se deforman y se mueven**: se aplican los pesos de piel PMX (BDEF, SDEF y QDEF), así que los modelos de MikuMikuDance siguen animaciones humanoides retargetizadas, incluidos brazos en pose A, manos y dedos.
- **Presentación (Windows)**: capturas PNG transparentes, GIF 360°, hoja de sprites 360° y vídeo MP4 (giro o animación actual).
- **QA del modelo**: la ventana de estadísticas revisa huesos, pesos, normales, triángulos degenerados y tamaños de textura, previsualiza LOD1/LOD2 y exporta un informe QA en texto o JSON.

## Lo que ofrece Chowme 3D

### Onion skin para animación

<p align="center">
  <img src="docs/assets/onion-skin.webp" width="900" alt="Chowme 3D mostrando los frames anteriores y siguientes de una animación como fantasmas de color de onion skin">
</p>

<p align="center"><em>Onion skin en acción: el frame actual de la animación se ve sólido mientras los frames anteriores y siguientes aparecen como siluetas fantasma de color.</em></p>

### Abrir e inspeccionar

- **21 formatos de modelo** en un solo visor: `.fbx`, `.glb`, `.gltf`, `.vrm`, `.pmx`, `.obj`, `.stl`, `.ply`, `.dae`, `.3ds`, `.3mf`, `.usd`, `.usda`, `.usdc`, `.usdz`, `.md2`, `.md3`, `.md5mesh`, `.wrl`, `.vrml` y `.x`.
- **Arrastrar y soltar** archivos o carpetas completas; un navegador de carpetas permite elegir modelos dentro de una carpeta soltada.
- **Archivos recientes** para acceso rápido, más **recarga automática cuando el archivo del modelo cambia**.
- **Panel de jerarquía**: recorre nodos y oculta o muestra objetos, con grupos de materiales plegables y controles para contraer o expandir todo.
- **Selección de malla**: selecciona mallas desde la jerarquía o haciendo clic en ellas en el visor, con un resaltado en wireframe.
- **Ventana de estadísticas** con información del modelo y metadatos específicos de VRM (versión, autores, licencia, uso permitido, huesos humanoides, materiales MToon).
- **Shape keys / morph targets**: los deslizadores deforman el modelo en vivo.
- **Animaciones**: reproducir, pausar, mover la línea de tiempo y avanzar frame a frame, con un límite de FPS ajustable y repetición.
- **Onion skin**: muestra los frames anteriores y siguientes de la animación como siluetas fantasma de color. Configura fantasmas por lado, separación temporal (frames o segundos, hasta 20 frames / 5 segundos), separación en profundidad, modo solo silueta, una pose de referencia fijada y si los fantasmas aparecen solo en pausa o se ocultan al repetir.
- **Historial**: deshacer y rehacer ediciones de materiales y shaders del modelo actual.

### Aspecto y renderizado

- **Tres modos de sombreado**: físico **PBR**, estilizado **Toon** y **Anime** con contornos.
- **Soporte de VRM MToon** para avatares anime, más renderizado a doble cara para modelos con normales invertidas.
- **Panel de ajustes de shader** (pestaña Model) con grupos plegables para **Common**, **Toon / Anime**, **Anime details**, **Halftone**, **Face shadow**, **PBR** y un **Reset tweaks** en un clic:
  - Corte del Toon, suavidad, multiplicador de sombra, luz de borde, banda de brillo, tinte de sombra, color y caída del borde, mezcla de luz y aumento de emisión.
  - Brillo de textura anime, suavidad de sombra, recibir sombra, borde de sombra (intensidad, ancho, color), segunda sombra de tres tonos (umbral, color, suavidad), degradado suave (color, intensidad, rango), brillo de pelo y color de pelo, color e intensidad de emisión anime, luz suave, borde usando el color de la luz y valor alfa.
  - Sombra de cara anime: modo de cara, escala UV, offsets UV e invertir UV.
  - Tinte Halftone/patrón: puntos, líneas o cruces, aplicado a sombra, segunda sombra o todo; espacio de superficie o de pantalla; fuente matemática o textura; densidad, ángulo, tamaño, rango, suavidad, color y fuerza.
  - MatCap: esferas integradas **Neutral, Warm, Metal y Toon**, o un mapa MatCap personalizado, con intensidad, tono, rotación, multiplicación y controles de desvanecimiento de sombra.
  - Efectos anime: indicador de fresnel y brillo de mejora, cada uno con controles de color y fuerza.
  - Ajustes PBR: fuerza de sombra, fuerza de normales, escala especular, mapeo **Parallax** (profundidad, capas mín./máx.) y **Tessellation** (nivel y altura).
- **Ajustes de shader por material y por objeto** mediante la ventana de Materials, con copiar/pegar ajustes entre materiales, mapas de textura personalizados (color base, normal, metal/rugosidad, oclusión, emisivo, MatCap, sombra de cara, patrón y altura) y controles de escala y tinte de textura.
- **Iluminación**: presets Studio, Sunset, Ocean y Night; presets de aspecto Unity, Unreal y Godot; luces key, fill y rim editables.
- **Entornos HDR/EXR**: carga imágenes Radiance `.hdr` u OpenEXR `.exr` para iluminación y reflejos, con controles de rotación, intensidad y fondo.
- **Tone mapping moderno**: ACES (Hill RRT+ODT), Reinhard extendido, Khronos Neutral y **AgX**, con entrada/salida sRGB real y controles de exposición, contraste y saturación.
- **Postprocesado**: bloom, viñeta, aberración cromática, grano de película y enfoque.
- **Sombras**, **rejilla** y un degradado de fondo limpio y personalizable.
- **Perfiles de calidad**: Fast, Balanced, High y Custom, que controlan sombras, nivel de teselación y compresión de texturas (RGBA, BC7, BC7 HQ).

### Vista y medición

- **Gizmo del visor estilo Blender**: haz clic en las bolas X, Y o Z (positivas o negativas) para ajustar una vista de eje; las bolas brillan al pasar el cursor.
- **Presets de vista**: Front, Back, Left, Right, Top y Bottom, compatibles con la cámara **ortográfica**.
- **Superposición de orientación de caras**: azul para caras frontales y rojo para caras traseras — detecta normales invertidas al instante.
- **Wireframe** con color y opacidad ajustables.
- **Herramienta de medición** con regla en cm o ft, estilos de regla seleccionables (línea simple, marcas, discontinua) y color ajustable.
- **Controles de rejilla y sombras**, modo presentación (pantalla completa) y captura PNG.
- **Comparar A/B**: dos modelos lado a lado, con cámaras y reproducción de animación sincronizadas opcionales. Cambia entre:
  - Vista lado a lado **A | B**.
  - Superposición **Curtain** con un divisor arrastrable.
  - Vista **Difference** que resalta los píxeles distintos y muestra el porcentaje que cambió.
  - Exporta la comparación actual como PNG.

### Comparar A/B con la vista de cortina

<p align="center">
  <img src="docs/assets/compare-curtain.png" width="800" alt="Vista de cortina de comparar A/B de Chowme 3D mostrando dos modelos divididos por un divisor vertical arrastrable">
</p>

<p align="center"><em>Vista de cortina de comparar A/B: arrastra el divisor para revelar un modelo sobre el otro.</em></p>

### Hazlo tuyo

- **13 temas de color**: Default, Light, Darkness, Ocean, Sakura, Forest, Sunset, Nord, Dracula, Matrix, Mocha, Lavender y Cyberpunk.
- **Imagen de fondo personalizada** de la interfaz detrás de los paneles y la barra de herramientas.
- **Atajos de teclado reasignables**, agrupados por categoría en un solo lugar.
- **Interfaz en inglés, español y japonés**, intercambiable al instante desde la barra de título.
- **Secciones del inspector plegables** para mantener en pantalla solo los controles que necesitas.

## Tecnologías de renderizado

Chowme 3D está construido como una aplicación de escritorio nativa, no como una app web envuelta.

| Capa | Tecnología |
|---|---|
| Interfaz de la aplicación | **C# / .NET 10 / WPF** en Windows x64; frontend **Avalonia 11.3** para Linux x64 |
| API de gráficos | **Veldrid 4.9** con **Direct3D 11** (motor actual, por defecto) o **Vulkan** — seleccionable en Settings en Windows; el frontend de Linux usa Vulkan |
| Shaders | Shaders personalizados para PBR metallic-roughness, sombreado toon/anime con contornos, shadow mapping, iluminación HDR de entorno, postprocesado, orientación de caras, wireframe, regla y gizmo del visor: **HLSL** compilado en tiempo de ejecución en Direct3D 11 y **SPIR-V** precompilado en Vulkan |
| Carga de modelos | **AssimpNetter 6.0.6** (Assimp) más cargadores propios para **VRM**, **PMX**, **VRML**, **OpenUSD** (mediante el convertidor incluido `chowme-usd.exe`) y contenido glTF |
| Decodificación de imágenes y texturas | **SixLabors.ImageSharp 3.1.12** más decodificadores propios de **Radiance HDR** y **OpenEXR** |
| Empaquetado | Publicación self-contained para Windows x64 + instalador **Inno Setup** (sin derechos de administrador); carpeta self-contained para Linux x64 + script de instalación por usuario |

El renderer es un pipeline compartido entre plataformas: una pasada de escena en tiempo real (Direct3D 11 o Vulkan) con shadow maps, iluminación de entorno y texturas de material, seguida de una pasada de postprocesado a pantalla completa (tone mapping, exposición, contraste, saturación, bloom, viñeta, aberración cromática, grano y enfoque). Las superposiciones como la regla, los ejes y la vista de orientación de caras comparten el mismo pipeline de GPU.

Las builds de Windows y Linux usan la misma fuente de shaders (`src/Chowme.Rendering/Shaders.cs`). Los archivos SPIR-V de Vulkan se generan a partir de esa fuente con un script reproducible, incluyendo la variante Y-flip de las superposiciones que usa el gizmo del visor:

```powershell
python tools/compile_shaders.py
```

## Sistemas operativos compatibles

- **Windows 10 x64** (versión 1809 / build 17763 o posterior) y **Windows 11 x64**
- **Linux x64 (preview, en desarrollo)**: frontend Avalonia con el renderer Vulkan. La interfaz ya sigue el diseño de Windows, con secciones plegables del inspector, pestañas Scene/Model, ventanas de Materials, Effects, Stats y Shortcuts, los ajustes ampliados de shader Anime/Toon (incluidos los controles Halftone), Compare A/B, onion skin, perfiles de calidad, selección de malla, el gizmo del visor clicable, orientación de caras y contornos Anime.

> **Linux todavía tiene correcciones pendientes.** La versión de Linux sirve para pruebas, pero faltan algunas funciones, están incompletas o tienen errores comparadas con Windows. Consulta [Problemas conocidos y trabajo pendiente en Linux](#problemas-conocidos-y-trabajo-pendiente-en-linux).

En Windows, elige **Settings → Graphics backend → Current (Direct3D 11)** o **Vulkan** y reinicia la app para cambiar. macOS no es compatible.

## Problemas conocidos y trabajo pendiente en Linux

La build de Linux es una preview activa y todavía necesita trabajo para igualar a Windows. Áreas conocidas que aún se corrigen o portan:

- La interfaz de Linux está en español, inglés y japonés. Usa el botón ES / EN / JA de la barra de título para cambiar; la app se reinicia y reabre el modelo actual. Algunos textos de diálogos y casos límite todavía pueden estar alineados con la versión de Windows.
- El paquete de Linux debe reconstruirse después de cambios en el código. Usa los comandos de [Compilar el proyecto](#compilar-el-proyecto).
- La release de Linux incluye un paquete `.deb` construido con `installer/linux/build-deb.sh` y un `installer/linux/install.sh` por usuario. AppImage todavía no está disponible.
- Algunos comportamientos de renderizado y shaders pueden diferir de Windows, especialmente en WSLg / Mesa Dozen (Vulkan sobre Direct3D 12).
- El rendimiento y la compatibilidad pueden variar entre drivers Vulkan y entornos de escritorio.

Si encuentras un problema en Linux, repórtalo con una captura, el modelo o formato de archivo, tu distribución, tu driver/GPU Vulkan y los pasos para reproducirlo.

## Requisitos de hardware

Chowme 3D es ligero, pero los modelos grandes, las texturas 4K y los visores de alta resolución se benefician de una GPU dedicada.

| | Mínimo | Recomendado | Escenas de gama alta / pesadas |
|---|---|---|---|
| **SO** | Windows 10 1809+ o 11, x64; o Linux x64 con Vulkan | Windows 10 22H2 / 11, x64; o Linux x64 | Windows 11 x64; o Linux x64 |
| **CPU** | Doble núcleo de 64 bits (x64) | 4 núcleos x64 | 6 núcleos o más |
| **RAM** | 4 GB | 8 GB | 16 GB o más |
| **GPU** | GPU compatible con DirectX 11 / Vulkan, Shader Model 5.0, 1 GB de VRAM | GPU dedicada DirectX 11 o Vulkan, 2 GB+ de VRAM | GPU dedicada, 4 GB+ de VRAM |
| **Almacenamiento** | ~200 MB libres | SSD, ~250 MB libres | SSD, espacio para bibliotecas grandes de modelos |
| **Pantalla** | 1280 × 720 | 1920 × 1080 | 1440p o 4K |

**No hay un requisito máximo estricto.** El rendimiento depende sobre todo de la complejidad del modelo, la resolución de las texturas, los mapas de entorno y el número de objetos animados. El límite de FPS de animación (1–240, por defecto 60) ayuda a mantener el rendimiento predecible en sistemas lentos.

## Requisitos de software

### Para usuarios finales

**No hace falta instalar nada extra.**

- La release es **self-contained** e incluye el runtime de .NET, tanto en Windows como en Linux.
- DirectX 11 y las bibliotecas del sistema necesarias vienen con Windows 10/11; instala el driver de gráficos actual de tu fabricante de GPU.
- El paquete de Linux no necesita .NET 10 instalado aparte. Necesita glibc 2.38+, un escritorio X11 y un driver Vulkan que funcione (`libvulkan1` más tu driver de GPU, por ejemplo `mesa-vulkan-drivers`). WSLg también funciona.
- El instalador de Windows se instala por usuario y **no requiere derechos de administrador**.
- No hace falta navegador web, Electron, Node.js, Python, Unity ni Unreal.
- No se necesita conexión a internet para ver modelos.

### Compilar el proyecto

- Windows 10/11 x64 o Linux x64
- **.NET 10 SDK**
- En Linux: glibc 2.38 o más reciente (por ejemplo Ubuntu 24.04+) y un loader Vulkan y driver de GPU que funcionen (`libvulkan1` + tu driver de GPU, por ejemplo `mesa-vulkan-drivers`)
- **Inno Setup 6** (solo para compilar el instalador `.exe`)
- Opcional: Python 3 con Pillow (solo para regenerar los recursos del logotipo desde `tools/logo-source.png`)
- Opcional: Python 3 y DXC (paquete NuGet Microsoft.Direct3D.DXC) para regenerar los shaders SPIR-V de Vulkan con `tools/compile_shaders.py`

```powershell
# Compilar y publicar la app self-contained de Windows
dotnet publish src/Chowme/Chowme.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishReadyToRun=true -p:DebugType=none -p:DebugSymbols=false -o build/publish

# Compilar el instalador
ISCC.exe installer\Chowme.iss
```

```bash
# Publicar el frontend self-contained de Linux (no necesita el runtime .NET 10)
dotnet publish src/Chowme.Linux/Chowme.Linux.csproj -c Release -r linux-x64 --self-contained true \
  -p:DebugType=none -p:DebugSymbols=false -o build/linux/Chowme-3D-linux-x64

# Ejecutarlo (o lanzar chowme-3d.desktop desde la carpeta del paquete)
chmod +x build/linux/Chowme-3D-linux-x64/Chowme build/linux/Chowme-3D-linux-x64/chowme-3d.desktop
./build/linux/Chowme-3D-linux-x64/Chowme model.glb

# Instalar para el usuario actual (entrada en el menú de aplicaciones y tipos de archivo)
sh installer/linux/install.sh build/linux/Chowme-3D-linux-x64

# Eliminar la instalación por usuario
sh installer/linux/install.sh --uninstall

# Crear un paquete Debian (.deb) desde la carpeta publicada (necesita dpkg-deb)
sh installer/linux/build-deb.sh build/linux/Chowme-3D-linux-x64 build/Chowme-3D-linux-x64.deb
```

El paquete incluye `Chowme`, `chowme-3d.desktop`, `chowme.png` y el runtime de .NET.

El resultado está en `build\publish\` y `build\Chowme-Setup-1.2.0.exe`.

```powershell
# Opcional: regenerar los shaders SPIR-V de Vulkan desde Shaders.cs
python tools/compile_shaders.py

# Ejecutar la suite de pruebas y las pruebas de imagen golden en Windows
dotnet run --project tests/Chowme.Tests -c Release -- --all-tests
dotnet run --project tests/Chowme.Tests -c Release -- --golden
```

## Idiomas

- **Interfaz:** inglés, español y japonés (cambia con ES / EN / JA en la barra de título). Cada etiqueta, diálogo, pestaña de ajustes y descripción de atajo está localizada.
- **README:** inglés, español y japonés (`README.md`, `README.es.md`, `README.ja.md`).

## Posicionamiento frente a la competencia

Chowme 3D no pretende reemplazar una suite completa de creación 3D. Es un visor dedicado y rápido para quienes quieren mirar modelos, no construir escenas dentro de ellos.

| Herramienta | Mejor para | Dónde se diferencia Chowme 3D |
|---|---|---|
| **Blender** | Modelado, esculpido, animación, renderizado y exportación completos | Blender es un DCC completo con una instalación grande y muchos ajustes. Chowme 3D abre un modelo al instante, lo muestra fielmente y ofrece herramientas de inspección enfocadas sin configurar proyectos. |
| **MeshLab** | Procesamiento de mallas, limpieza, análisis y flujos de impresión 3D | MeshLab es técnico y está enfocado en geometría. Chowme 3D se enfoca en cómo se ve un modelo, con sombreado PBR/toon/anime, soporte VRM/PMX y presentación limpia. |
| **Windows 3D Viewer / Photos** | Vistas previas básicas integradas | Los visores de Windows tienen cobertura limitada de formatos y poco control sobre materiales anime, entornos HDR, tone mapping y superposiciones de inspección. |
| **Visores 3D web** (visores glTF, visores online) | Compartir e incrustar rápido en navegadores | Los visores web suelen pedir subir archivos o usar un navegador y tienen flujos locales limitados. Chowme 3D es nativo, offline, privado y soporta muchos formatos más allá de glTF. |
| **Unity / Unreal Engine** | Autoría, gameplay, vistas previas fieles al motor | Los motores son la herramienta correcta para hacer juegos, pero son pesados para una mirada rápida y pueden exigir importaciones, materiales y compilación de shaders. Chowme 3D da a avatares anime y recursos comprados un camino directo a la pantalla. |
| **VRoid Studio** | Crear avatares VRM | VRoid es un creador de avatares, no un visor de modelos general. Chowme 3D inspecciona archivos VRM exportados junto con FBX, PMX, glTF y muchos otros formatos. |

En resumen: **Blender para crear, Chowme 3D para ver.**

## ¿Para quién es Chowme 3D?

- **Creadores de anime y VRM** que quieren previsualizar avatares, materiales MToon y shape keys sin abrir Unity.
- **Usuarios de MikuMikuDance (PMX)** que necesitan una forma rápida y moderna de inspeccionar modelos y movimientos.
- **Desarrolladores de juegos, modders y artistas técnicos** que revisan modelos, normales, orientación de caras, materiales, animaciones y ajustes de shader.
- **Compradores de recursos 3D** que quieren verificar lo que compraron antes de importarlo a un proyecto.
- **Aficionados a la impresión 3D y el CAD** que abren archivos STL, OBJ, 3MF, PLY y otros formatos de malla y los miden.
- **Estudiantes, educadores y aficionados** que necesitan un visor 3D local, simple y confiable.
- **Cualquiera** que alguna vez haya hecho doble clic en un archivo 3D y haya deseado que simplemente se abriera, se viera bien y le dejara mirar alrededor.

## Actualizaciones y calidad

Chowme 3D está en desarrollo activo y tengo muchas ideas que quiero implementar en este software. Vienen más actualizaciones pronto, con mejoras en cada área: estabilidad, rendimiento, soporte de formatos, calidad de renderizado, sombreado, iluminación, herramientas, interfaz y pulido general. Cada sección de la aplicación seguirá recibiendo mejoras. La versión 1.2.0 es el punto de partida, no la meta final.

Los comentarios, reportes de errores y solicitudes de funciones son bienvenidos. El objetivo es simple: un visor rápido, hermoso, confiable y que respete tu tiempo.

## Ambiciones

Tengo ambición por este proyecto. Chowme 3D nació porque ningún visor existente me daba la experiencia que quería — y pienso seguir mejorándolo: más formatos, más capacidades de renderizado, mejor rendimiento, herramientas de inspección más profundas, una release de Linux que iguale a Windows y, con el tiempo, soporte para más plataformas. Cada estrella, compartida, reporte y sugerencia ayuda a moverlo hacia adelante.

## Apoya el proyecto

Chowme 3D es un proyecto hecho por pasión. Si te ahorra tiempo o mejora tu flujo de trabajo 3D, puedes apoyarlo:

- **Dando una estrella al repositorio** en GitHub.
- **Patrocinando el proyecto** para apoyar el desarrollo continuo.
- **Compartiéndolo** con artistas, modders y desarrolladores que trabajan con recursos 3D.
- **Reportando errores y sugiriendo funciones** — los casos reales dan forma a la hoja de ruta.
- **Siguiendo a [@CruelBoxDevs en X](https://x.com/CruelBoxDevs)** para ver actualizaciones.

### Donaciones cripto (Polygon PoS / POL)

Si quieres apoyar el desarrollo con cripto, puedes enviar **USDC** o **USDT** en la red **Polygon PoS (POL)**:

| USDC (Polygon PoS / POL) | USDT (Polygon PoS / POL) |
|:---:|:---:|
| <img src="docs/assets/donate-usdc.png" width="220" alt="Código QR de USDC Polygon PoS"> | <img src="docs/assets/donate-usdt.png" width="220" alt="Código QR de USDT Polygon PoS"> |
| `0x1b68057e561b096b2e2d7b3786b0681e8808d525` | `0x78d2716eee6113dbd8426fb8b36381d06b2b153e` |

- **USDC — Polygon PoS (POL):** `0x1b68057e561b096b2e2d7b3786b0681e8808d525`
- **USDT — Polygon PoS (POL):** `0x78d2716eee6113dbd8426fb8b36381d06b2b153e`

> **Importante:** envía solo por la red **Polygon PoS (POL)**. Las transferencias hechas por otra red o token pueden perderse. Revisa siempre dos veces la dirección y la red en tu billetera antes de enviar.

### ¿Encontraste un error o un problema?

¡Repórtalo! Abre un issue en la página de GitHub Issues e **incluye imágenes o capturas** que muestren el problema. Si puedes, agrega también los pasos para reproducirlo, el modelo o formato de archivo involucrado, tu versión de Windows o Linux y el modelo de tu GPU. Para Linux, menciona también tu driver Vulkan y tu entorno de escritorio (por ejemplo WSLg, X11, Mesa o NVIDIA). Los reportes claros con imágenes me ayudan a corregir problemas más rápido y a mejorar las próximas actualizaciones.

Gracias por usar Chowme 3D.

## Licencia

Chowme 3D se publica bajo la Licencia MIT. Consulta [LICENSE](LICENSE).

---

**Chowme 3D** · Versión 1.2.0 · Proyecto hecho por **Richard A. Nuñez V.** · [https://x.com/CruelBoxDevs](https://x.com/CruelBoxDevs)

<p align="center">Vibe coded with the heart ❤️</p>
