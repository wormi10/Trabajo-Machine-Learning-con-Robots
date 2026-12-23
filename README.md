# Control y Navegación de un Dron en Unity mediante Aprendizaje por Refuerzo (ML-Agents)

Proyecto de simulación y entrenamiento de un cuadricóptero autónomo en **Unity 6** con **ML-Agents** (algoritmo PPO) capaz de navegar hacia metas 3D aleatorias, estabilizarse sobre el objetivo y esquivar obstáculos dinámicos (paredes verticales y horizontales) utilizando un sensor ToF 3D simulado de 14 haces.


---

## Estructura del repositorio

```text
.
├── asdad/                       # Proyecto de Unity (escena de entrenamiento y evaluación)
│   ├── Assets/
│   │   ├── AgentesDron.cs       # Agente ML-Agents (27 observaciones: 13 estado/IMU + 14 rayos ToF 3D)
│   │   ├── MetaAleatoria.cs     # Generación aleatoria de metas 3D
│   │   ├── ParedObstaculo.cs    # Generación y orientación de paredes obstáculo (vertical/horizontal)
│   │   ├── Drone.onnx           # Modelo ONNX integrado en Assets
│   │   └── Scenes/
│   │       └── SampleScene.unity
│   ├── Packages/                # Dependencias de Unity (ML-Agents 4.1.0, URP 17.6.0)
│   └── ProjectSettings/         # Configuración del proyecto Unity (capas, física, etc.)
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

### A. Ejecutar el modelo entrenado en Unity (Inferencia)

1. Clonar o descargar este repositorio:
   ```powershell
   git clone https://github.com/wormi10/Trabajo-Machine-Learning-con-Robots.git
   ```
2. Abrir **Unity Hub** → **Add** → **Add project from disk** y seleccionar la carpeta `asdad/`.
3. Abrir el proyecto con **Unity `6000.6.2f1`**.
4. Abrir la escena `Assets/Scenes/SampleScene.unity`.
5. (Opcional) Verificar que el agente del dron tiene asignado el modelo `.onnx` en el componente **Behavior Parameters**:
   - **Behavior Name:** `Drone`
   - **Model:** `Assets/Drone.onnx` (o arrastrar `models/dron_tof_paredes_v7.onnx` a `Assets/` y asignarlo)
   - **Behavior Type:** `Inference Only`
   - En el script `DroneAgent`, se puede activar `Continuous Test Mode` para probar vuelos continuos sin reiniciar episodio.
6. Pulsar **Play** en el Editor de Unity.

### B. Reproducir el entrenamiento desde cero

1. Abrir `asdad/` en Unity y comprobar en **Behavior Parameters** que **Behavior Type** está en `Default` y el campo **Model** está vacío (`None`).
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
