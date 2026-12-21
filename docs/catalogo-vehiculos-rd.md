# Catálogo dominicano de vehículos

El portal consulta PostgreSQL a través de la API. El lote inicial `data/catalogo/rd-2025-v1.csv` contiene estadísticas de marcas y colores de automóviles y jeeps, más modelos curados. Los modelos se ordenan por nombre. El orden de frecuencia suma los conteos explícitos de los cuadros del boletín. Una marca sin una cifra publicada para una clase tiene cobertura parcial. Las agrupaciones «Otros» y los subtotales se excluyen. Gris y Plateado conservan entradas distintas.

- Fuente de frecuencias y corte del 31 de diciembre de 2025. [DGII, libro oficial y cuadros 2.10.2, 2.10.4, 2.11.1 y 2.11.2](https://www.dgii.gov.do/estadisticas/parqueVehicular/1Informes%20Parque%20Vehicular/ParqueVehicular2025.zip)
- Referencias de modelos en la columna `fuente`. vPIC respalda la existencia del nombre y se complementa con fuentes dominicanas. Para ampliar la cobertura del parque, solicitar a la DGII conteos por clase, marca, modelo y año. [Cobertura vPIC](https://vpic.nhtsa.dot.gov/api/Home/Index/FAQ) · [Respuesta de la DGII](https://ayuda.dgii.gov.do/conversations/discusiones/parque-vehicular-por-modelos/6255f35b758c8e3b10e8faab)

## Solicitud de datos agregados a la DGII

Texto propuesto para SAIP. «Para el proyecto académico AutoCheck del INTEC, solicitamos un archivo CSV o XLSX del parque vehicular al corte anual más reciente, con conteo por clase, marca, modelo y año de fabricación. Solicitamos también un tabulado independiente de conteo por clase y color, y el diccionario de códigos y nombres utilizados. Agradecemos indicar la definición de vehículo incluido, los valores agrupados o faltantes, el corte y las condiciones de reutilización y publicación. Solicitamos datos exclusivamente agregados, sin placas, VIN, titulares ni otros identificadores individuales».

## Preparar y publicar un lote

Revisar fuente, condiciones de reutilización, corte, cobertura, coincidencias y registros afectados. El archivo conserva conteos separados de automóviles y jeeps. Los modelos requieren una marca ya publicada o incluida en el mismo lote. La clave normalizada conserva los UUID ya existentes.

En entornos sin el lanzador de Windows, sustituir `py` por `python3` en todos los comandos de publicación y revisión. Por ejemplo, `python3 -m pip install "psycopg[binary]>=3.2,<4"` y `python3 scripts/import-vehicle-catalog.py --pendientes`.

Aplicar las migraciones EF primero. Desde la raíz del backend, con Python 3 y el DSN de mantenimiento configurado en `AUTOCHECK_CATALOGO_DSN`, utilizar el modo de simulación y revisar el resultado antes de pasar `--aplicar`.

```powershell
py -m pip install "psycopg[binary]>=3.2,<4"
py scripts/import-vehicle-catalog.py --lote data/catalogo/rd-2025-v1.csv
py scripts/import-vehicle-catalog.py --lote data/catalogo/rd-2025-v1.csv --aplicar
```

Guardar el lote previo y, para una corrección, publicar otro CSV con los valores anteriores y `activo=false` para las entradas que deban salir del selector. El importador conserva las referencias de los vehículos y registra el resultado de cada publicación que produjo cambios. Las solicitudes asociadas a una opción retirada vuelven a mostrarse pendientes en el portal hasta que la opción se reactive o se revise.

## Registrar opciones en el portal

Un administrador global puede abrir **Catálogo vehicular** en el menú de administración, elegir marca, modelo o color y guardar el nombre. Para un modelo debe seleccionar una marca activa. El nombre admite hasta 80 caracteres tras normalizar a NFC y su clave de búsqueda hasta 160. La opción queda disponible de inmediato y la API registra el administrador que la creó. Las solicitudes pendientes que coinciden con el nombre normalizado y con la marca, cuando corresponda, pasan a «Disponible».

## Revisar solicitudes

```powershell
py scripts/import-vehicle-catalog.py --pendientes
py scripts/import-vehicle-catalog.py --solicitud <UUID> --opcion <UUID_CANONICO> --aplicar
py scripts/import-vehicle-catalog.py --solicitud <UUID> --rechazar "Motivo que verá el ciudadano" --aplicar
```

Una solicitud cuyo nombre y marca coinciden con un ítem del lote se vincula durante la publicación. Para una variante de nombre que identifica una opción existente, usar `--opcion` después de revisar la evidencia. El ciudadano consulta el estado desde Mis vehículos y puede iniciar el alta con la opción canónica una vez disponible.

## Verificar antes de promover

Probar migración desde una base vacía y desde la revisión anterior, ejecutar dos veces el lote y comprobar que la segunda aplicación registra cero cambios. Revisar en la API la sesión, los roles, el alcance de las lecturas, la selección activa y los errores. Desplegar el frontend después de verificar la API y actualizar la revisión fijada en el CI del frontend cuando el commit de la API esté disponible en GitHub.
