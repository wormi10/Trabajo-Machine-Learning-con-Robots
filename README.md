# Control y Navegación de un Dron en Unity mediante Aprendizaje por Refuerzo (ML-Agents)

Proyecto de simulación y entrenamiento de un cuadricóptero autónomo en **Unity 6** con **ML-Agents** (algoritmo PPO) capaz de navegar hacia metas 3D aleatorias, estabilizarse sobre el objetivo y esquivar obstáculos dinámicos (paredes verticales y horizontales) utilizando un sensor ToF 3D simulado de 14 haces.


---

## Estructura del repositorio

El repositorio contiene los **dos proyectos de Unity por separado** según su finalidad:

```text
.
├── PruebasDron/                 # Proyecto de Unity para pruebas y demostración individual (inferencia)
│   ├── Assets/
│   │   ├── AgentesDron.cs       # Agente ML-Agents (27 observaciones: 13 estado/IMU + 14 rayos ToF 3D)
│   │   ├── MetaAleatoria.cs     # Generación aleatoria de metas 3D
│   │   ├── ParedObstaculo.cs    # Generación y orientación de paredes obstáculo (vertical/horizontal)
│   │   ├── CamaraLibreDron.cs   # Control de cámara libre y seguimiento automático del dron
│   │   ├── Area_1.prefab        # Prefab completo (dron + pared + meta)
│   │   ├── Models/
│   │   │   ├── Drone_Final_v7.onnx  # Modelo final entrenado (asignado por defecto)
│   │   │   └── Drone_v6.onnx        # Modelo alternativo v6
│   │   ├── Editor/
│   │   │   └── PruebasDronSetup.cs  # Utilidad de menú para montar/resetear la escena de prueba
│   │   └── Scenes/
│   │       └── SampleScene.unity
│   ├── Packages/                # Dependencias de Unity (ML-Agents 4.1.0, URP 17.6.0, Input System 1.20.0)
│   └── ProjectSettings/         # Capas (Drone, Wall), matriz de colisiones y física
├── asdad/                       # Proyecto de Unity para entrenamiento masivo (malla de agentes)
│   ├── Assets/
│   │   ├── AgentesDron.cs
│   │   ├── MetaAleatoria.cs
│   │   ├── ParedObstaculo.cs
│   │   ├── Area_1.prefab
│   │   └── Scenes/
│   │       └── SampleScene.unity
│   ├── Packages/
│   └── ProjectSettings/
├── config/                      # Configuraciones YAML de entrenamiento PPO y currículum
│   ├── dron_tof_paredes_v7.yaml # Configuración final con currículum progresivo (4M pasos)
│   ├── dron_tof_paredes_v6.yaml # Configuración sin currículum (2.5M pasos)
│   ├── drone_config.yaml        # Configuración base sin paredes
│   └── entrenar_v2.ps1          # Script PowerShell de apoyo para lanzar entrenamientos
└── models/                      # Modelos entrenados listos para inferencia (.onnx)
    ├── dron_tof_paredes_v7.onnx
    └── dron_tof_paredes_v6.onnx
```

---

## Requisitos previos

### 1. Para ejecutar la simulación (inferencia en Unity)
- **Unity Hub** con **Unity Editor `6000.6.2f1`** (Unity 6).
- Paquetes de Unity: `com.unity.ml-agents` (`4.1.0`), `com.unity.ai.inference` (`2.6.1`) y `com.unity.render-pipelines.universal` (`17.6.0`).

#### Cómo añadir/verificar el paquete ML-Agents en Unity
Al abrir el proyecto, Unity descarga automáticamente las dependencias indicadas en `Packages/manifest.json`. Si necesitas instalar el paquete manualmente o verificar su versión:
1. En Unity, abre **`Window → Package Manager`**.
2. Pulsa el botón **`+`** (esquina superior izquierda) y selecciona **`Install package by name...`** (o **`Add package by name...`**).
3. En **Name**, escribe `com.unity.ml-agents` y en **Version**, escribe `4.1.0` (opcional), luego pulsa **Install**.
4. Comprueba que también aparece instalado **Inference Engine** (`com.unity.ai.inference`, versión `2.6.1`), necesario para ejecutar los modelos `.onnx`.

### 2. Para reproducir el entrenamiento (entorno Python)
- **Python `3.10.12`** (versión exacta recomendada y probada con ML-Agents 1.1.0).
- **ML-Agents Python (`1.1.0`)** y **PyTorch (`2.2.2`)**.

#### Crear el entorno virtual con Python `3.10.12` (Windows PowerShell)

**Opción A — Usando `venv` (con Python 3.10 instalado en el sistema):**
```powershell
py -3.10 -m venv .venv_mlagents
.\.venv_mlagents\Scripts\Activate.ps1
python --version   # Debe mostrar Python 3.10.12
python -m pip install --upgrade pip
pip install torch==2.2.2
pip install mlagents==1.1.0
```

**Opción B — Usando Conda / Miniconda:**
```powershell
conda create -n mlagents python=3.10.12 -y
conda activate mlagents
pip install torch==2.2.2
pip install mlagents==1.1.0
```

---

## Instrucciones de instalación y ejecución

### A. Ejecutar el proyecto de pruebas en Unity (`PruebasDron` — Inferencia)

1. Clonar o descargar este repositorio:
   ```powershell
   git clone https://github.com/wormi10/Trabajo-Machine-Learning-con-Robots.git
   ```
2. Abrir **Unity Hub** → **Add** → **Add project from disk** y seleccionar la carpeta **`PruebasDron/`**.
3. Abrir el proyecto con **Unity `6000.6.2f1`**.
4. Abrir la escena `Assets/Scenes/SampleScene.unity`.
   - *(Opcional)* Si deseas reconstruir la escena por defecto, en el menú superior pulsa **`PruebasDron → Montar Escena de Prueba`**.
5. Verificar en `Area_1 → drone2 → Behavior Parameters` que:
   - **Behavior Name:** `Drone`
   - **Model:** `Assets/Models/Drone_Final_v7.onnx` (también disponible `Drone_v6.onnx`)
   - **Behavior Type:** `Inference Only`
   - **Decision Period** (en `Decision Requester`): `2`
6. Pulsar **Play** en el Editor de Unity. Al estabilizarse sobre cada esfera objetivo, se genera automáticamente la siguiente meta aleatoria y una nueva pared obstáculo (vertical u horizontal).

#### Controles de cámara en `PruebasDron` (`CamaraLibreDron`)
- **`W / A / S / D`** o **Flechas:** desplazar la cámara.
- **`E` / `Espacio`** y **`Q` / `Ctrl`:** subir y bajar.
- **`Shift` izquierdo:** aumentar velocidad de movimiento.
- **Clic derecho mantenido + ratón:** rotar la vista.
- **Rueda del ratón:** acercar / alejar.
- **`F`:** volver a centrar la cámara en el dron.
- **`C`:** alternar entre cámara libre y seguimiento automático del dron.

#### Ajuste de la pared obstáculo (`Area_1 → Pared → Pared Obstaculo`)
- **`Orientation Mode`:** `Aleatoria`, `SoloVertical` o `SoloHorizontal`.
- **`Vertical Size` / `Horizontal Size`:** dimensiones en metros (`2.2 × 2.2 × 0.15` por defecto).
- **`Wall Size Scale`:** multiplicador rápido de escala (`0.2` a `1.5`).

### B. Reproducir el entrenamiento desde cero (`asdad`)

1. Abrir la carpeta **`asdad/`** en **Unity Hub** con **Unity `6000.6.2f1`** y comprobar en **Behavior Parameters** que **Behavior Type** está en `Default` y el campo **Model** está vacío (`None`).
2. Activar el entorno virtual de Python y ejecutar `mlagents-learn` desde la raíz del repositorio:

   ```powershell
   mlagents-learn config/dron_tof_paredes_v7.yaml --run-id=dron_tof_paredes_v7 --force
   ```

3. Cuando la consola muestre `Start training by pressing the Play button in the Unity Editor`, pulsar **Play** en Unity.
4. Para entrenar sin interfaz gráfica usando una *Build* ejecutable de Unity (`File → Build Profiles → Build`):

   ```powershell
   mlagents-learn config/dron_tof_paredes_v7.yaml --env="Build/asdad.exe" --no-graphics --run-id=dron_tof_paredes_v7 --force
   ```

5. Para monitorizar las métricas de entrenamiento en TensorBoard:

   ```powershell
   tensorboard --logdir results
   ```

---

## Resumen técnico del agente

- **Observaciones (27):** posición relativa de la meta (3), velocidad lineal local (3), velocidad angular / giroscopio (3), vector gravedad local (3), distancia a la meta (1) y 14 haces de distancia del sensor ToF 3D (6 cardinales + 8 diagonales, alcance 4 m).
- **Acciones continuas (4):** empuje normalizado de los 4 motores del cuadricóptero.
- **Currículum (`dron_tof_paredes_v7.yaml`):** 3 fases progresivas que incrementan la probabilidad de aparición de paredes (`0.0 → 0.5 → 1.0`), escala del obstáculo (`0.5 → 0.7 → 1.0`) y número de metas por episodio (`1 → 2 → 3`).
