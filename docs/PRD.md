# PRD: servidor MCP del INE en .NET

**Versión 2.0** · 22 de diciembre de 2026 · Corresponde a la versión 1.0.0 del servidor

La versión 1 describía lo que se quería construir. Esta corrige lo que no coincidía con la API real del INE, fija las decisiones que quedaban abiertas y añade la demo y la guía de Azure. Los cambios están en el [anexo A](#anexo-a-cambios-respecto-a-la-versión-1).

## 1. Resumen

Un servidor MCP en .NET permite que un asistente responda en lenguaje natural con estadísticas oficiales de España, consultadas en el momento a la API pública del INE. Cada cifra llega con su tabla de origen, los filtros aplicados y el periodo.

Es un proyecto **no oficial**. Toma como referencia funcional el servidor oficial <a href="https://github.com/es-ine/mcp" target="_blank" rel="noopener noreferrer">es-ine/mcp</a>, escrito en Python: mismas cinco herramientas y mismo recorrido, con código propio.

### Por qué hacerlo si ya existe el oficial

- Para equipos que trabajan con .NET y Azure y quieren mantenerlo, ampliarlo o integrarlo con lo que ya usan.
- Para tener errores que el asistente pueda entender y corregir, y límites que protejan al INE y a quien lo aloja.
- Para usarlo con licencia MIT.

## 2. Objetivos y límites

### Objetivos

1. Resolver una pregunta estadística sin que la persona conozca los identificadores del INE.
2. No inventar: toda cifra procede del INE y se puede comprobar con un enlace.
3. Funcionar igual en local (`stdio`) y alojado (Streamable HTTP).
4. Poder probarlo en minutos, con una demo de chat.
5. Poder alojarlo en Azure siguiendo pasos concretos.

### Fuera de alcance

- Escribir o publicar datos en el INE.
- Almacenar estadísticas o copiar el catálogo.
- Interpretar, estimar o completar cifras en el servidor.
- Búsqueda semántica propia. La búsqueda es por palabras; los sinónimos los pone el asistente.
- Un producto de chat. La demo es para probar en local.
- El transporte HTTP+SSE heredado.

## 3. Usuarios y casos de uso

| Usuario | Necesidad |
|---|---|
| Quien pregunta (periodista, analista, ciudadano) | La cifra, su periodo y su fuente |
| Quien desarrolla en .NET | Conectar el servidor a su cliente o integrarlo en su aplicación |
| Quien administra Azure | Alojarlo con acceso controlado y un coste previsible |

Preguntas de referencia. Las tres primeras se han resuelto con la API real, llamando a las herramientas en orden:

1. «Dame las últimas cuatro tasas trimestrales de paro de los hombres en Murcia.» → tabla 65349
2. «¿Cuál fue la evolución del IPC en Madrid durante el último año?» → tabla 76141
3. «¿Qué tablas de la EPA desglosan el paro por edad y sexo?» → pasos 1 y 2
4. «¿Cuántas personas viven en cada provincia según la última cifra publicada?»

## 4. Requisitos funcionales

### 4.1 Herramientas

| ID | Herramienta | Entrada | Resultado |
|---|---|---|---|
| F1 | `ine_select_operation` | Términos opcionales | Operaciones con ID, código, nombre y descripción |
| F2 | `ine_select_multiple_tables` | Hasta 10 operaciones y términos opcionales | Tablas de cada una, con periodicidad y vigencia |
| F3 | `ine_select_multiple_table_groups` | Hasta 10 tablas | Dimensiones de cada una |
| F4 | `ine_select_multiple_values` | Una tabla y hasta 10 de sus grupos | Valores, cada uno con su filtro ya construido |
| F5 | `ine_select_multiple_table_data` | Una tabla, filtros y periodo | Series, observaciones y fuente |

El contrato completo está en [herramientas.md](herramientas.md).

### 4.2 Reglas comunes

- **F6.** Todas llevan `readOnlyHint` y `openWorldHint`; las cuatro primeras, también `idempotentHint`. La de datos no, porque el INE puede actualizar las cifras entre dos llamadas.
- **F7.** Cada respuesta contiene los identificadores que pide la siguiente herramienta y un `nextStep` que la nombra.
- **F8.** Las listas se pasan como arrays, no como texto separado por comas.
- **F9.** La búsqueda no distingue mayúsculas ni tildes. Un código o ID exacto va primero.
- **F10.** En un lote, el fallo de un elemento no oculta los demás. La llamada solo es un error si fallan todos.
- **F11.** Si una lista se recorta por `limit`, la respuesta lo avisa y dice cuántos resultados hay.

### 4.3 Datos

- **F12.** Los filtros tienen la forma `variable:valor`. La variable es el campo `FK_Variable` de cada valor, **no el ID del grupo**. El servidor entrega el filtro hecho para que nadie lo construya a mano.
- **F13.** Varios valores de una variable son alternativas; los filtros de variables distintas se cruzan.
- **F14.** El periodo se pide por últimos periodos (1 por defecto) o por fechas, nunca ambos.
- **F15.** Las cifras se entregan como llegan del INE. Las series sin datos se omiten con un aviso.
- **F16.** Si la respuesta supera el límite, se rechaza y se explica cómo reducirla. No se recorta: unos datos parciales podrían pasar por completos.
- **F17.** Si no hay datos en los últimos periodos, el error advierte de que la tabla puede estar sustituida.

### 4.4 Trazabilidad

- **F18.** Toda respuesta de datos incluye instituto, API, ID y URL pública de la tabla, filtros enviados y periodo pedido.
- **F19.** Incluye también la operación, el nombre de la tabla y su última actualización cuando se conocen.
- **F20.** Las instrucciones del servidor piden al asistente que cite la fuente, indique periodo y unidad y no atribuya su interpretación al INE. Son las <a href="https://www.ine.es/dyngs/AYU/index.htm?cid=125" target="_blank" rel="noopener noreferrer">condiciones de reutilización</a> del INE (CC BY 4.0).

### 4.5 Errores

- **F21.** Los errores llevan `code`, `message` y `retryable` y, cuando se conocen, `status`, `identifier` y `nextStep`.
- **F22.** Un fallo del INE nunca se presenta como falta de datos.
- **F23.** Cuando el INE responde 500, el servidor comprueba los metadatos para distinguir un identificador erróneo de una caída.
- **F24.** Los fallos internos no muestran detalles al cliente.

### 4.6 Demo de chat

Una página HTML servida por un proceso local de .NET.

- **F25.** Chat con Claude conectado al servidor MCP por `stdio` o, si se indica, a uno remoto.
- **F26.** Cada llamada a una herramienta se ve en la conversación y se puede desplegar para consultar qué se envió y qué llegó.
- **F27.** La conversación tiene memoria: se puede repreguntar («¿y las mujeres?»).
- **F28.** Un explorador permite llamar a las cinco herramientas a mano, **sin clave de API**.
- **F29.** Las credenciales de Claude se quedan en el proceso local. El navegador nunca las recibe.
- **F30.** Solo escucha en `localhost`, no carga recursos externos y muestra como texto lo que devuelven el modelo y el INE, sin interpretarlo como HTML.
- **F31.** Muestra que es una demo no oficial.

La página no puede llamar por sí sola al servidor MCP y a Claude: expondría la clave a cualquiera que la abriera. De ahí el proceso local.

## 5. Integración con la API del INE

Base: `https://servicios.ine.es/wstempus/js/ES`. Documentación: <a href="https://www.ine.es/dyngs/DAB/index.htm?cid=1100" target="_blank" rel="noopener noreferrer">referencia</a> y <a href="https://www.ine.es/dyngs/DAB/index.htm?cid=1102" target="_blank" rel="noopener noreferrer">datos de una tabla</a>.

| Necesidad | Endpoint |
|---|---|
| Operaciones | `/OPERACIONES_DISPONIBLES?page=N` |
| Tablas de una operación | `/TABLAS_OPERACION/{operación}?page=N` |
| Grupos de una tabla | `/GRUPOS_TABLA/{tabla}` |
| Valores de un grupo | `/VALORES_GRUPOSTABLA/{tabla}/{grupo}?det=0` |
| Datos | `/DATOS_TABLA/{tabla}?tv=…&nult=…` o `date=…`, con `tip=A` |

### 5.1 Comportamiento comprobado

Observado en la API real en diciembre de 2026. Condiciona el diseño y conviene volver a comprobarlo si algo cambia.

| Hecho | Consecuencia |
|---|---|
| `det=0` devuelve `FK_Variable`; `det=1` lo sustituye por un objeto `Variable` | Se pide `det=0` |
| Una tabla inexistente responde 404 con HTML | Se traduce a `INE_TABLE_NOT_FOUND` |
| Un filtro, grupo u operación inexistentes responden **500** | El 500 no se reintenta; se diagnostica |
| Según el INE, las consultas demasiado grandes responden **200** con un campo `status` | Se comprueba el cuerpo, no solo el código HTTP |
| `nult` cuenta desde hoy: la tabla 24080 tiene datos hasta 2025, pero `nult=4` responde series vacías | F17 y uso de fechas |
| Hay tablas con el mismo nombre que solo difieren en la periodicidad | Se devuelven periodicidad y fechas |
| El catálogo de la EPA (1.093 tablas) tarda unos 20 s | 40 s por intento y 6 h de caché |
| Las tablas *tpx* (por ejemplo, 33387) no publican grupos y se filtran con códigos alfanuméricos | No admitidas en esta versión |

### 5.2 Cliente HTTP

- `IHttpClientFactory`, `User-Agent` identificable, sin datos personales, y sin seguir redirecciones.
- Hasta 2 reintentos con espera exponencial y aleatoria ante errores de conexión, tiempo agotado, 408, 429, 502, 503 y 504. Ninguno ante 500 ni otros 4xx.
- 40 s por intento y 90 s en total.
- 5 peticiones simultáneas **por proceso**, no por llamada: así, varias llamadas a la vez no multiplican la carga sobre el INE.
- Caché en memoria de catálogos (6 h) y metadatos (15 min), limitada a 128 MB. **Los datos no se guardan nunca.**

## 6. Arquitectura

```mermaid
flowchart LR
    C[Cliente MCP] -->|stdio| S
    C -->|HTTPS /mcp| E[Entra ID en Azure] --> S
    D[Demo local] -->|stdio o HTTP| S
    D --> A[API de Claude]
    S[IneTools] --> K[IneCatalog] --> P[IneApiClient: caché, reintentos, límites]
    S --> P
    P -->|HTTPS| I[API del INE]
```

| Componente | Responsabilidad |
|---|---|
| `Program` | Transporte, límites HTTP, control de origen y `/health` |
| `IneTools` | Las cinco herramientas |
| `IneCatalog`, `IneSearch` | Operaciones, tablas y búsqueda por palabras |
| `IneApiClient` | Única puerta al INE |
| `IneValidation` | Comprobación de entradas |
| `IneContracts`, `IneException` | Respuestas y errores |
| `IneTelemetry` | Métricas |

### Decisiones

| Decisión | Motivo |
|---|---|
| .NET 10 y <a href="https://github.com/modelcontextprotocol/csharp-sdk" target="_blank" rel="noopener noreferrer">SDK oficial de MCP para C#</a> | Versión con soporte prolongado; el SDK resuelve la negociación del protocolo |
| Un ejecutable con dos transportes, `stdio` por defecto | Es lo que espera un cliente local. La imagen Docker arranca en HTTP |
| HTTP sin estado | Permite varias réplicas sin afinidad de sesión |
| Descripciones de las herramientas en inglés; mensajes en español | Las descripciones guían al modelo; los mensajes puede leerlos una persona |
| Autenticación fuera del servidor | La resuelve la plataforma y el código no maneja credenciales |
| Caché en memoria, sin Redis | Solo guarda catálogos que se recuperan solos |

## 7. Seguridad y privacidad

- **S1.** Ninguna herramienta acepta URL. El destino es configuración de quien aloja el servidor.
- **S2.** Todo identificador y filtro se valida antes de formar parte de una dirección.
- **S3.** Un endpoint accesible desde Internet exige Microsoft Entra ID o equivalente. La plantilla de Azure falla si se intenta publicar sin él.
- **S4.** Se comprueba la cabecera `Origin`, como pide la especificación de MCP.
- **S5.** Límites: 120 peticiones por minuto e IP, cuerpo de 256 KB, 10 elementos por lote y 100.000 caracteres por respuesta de datos.
- **S6.** No se registran las consultas, los tokens ni las cabeceras.
- **S7.** No hacen falta secretos. En Azure, la imagen se descarga con identidad administrada, así que no se necesita Key Vault.
- **S8.** El código tiene licencia MIT y no incluye código del servidor oficial (EUPL-1.2).

## 8. Requisitos no funcionales

| Requisito | Objetivo | Cómo se comprueba |
|---|---|---|
| Disponibilidad | 99,5 % mensual, sin contar las caídas del INE | Azure Monitor sobre `/health`, con dos réplicas |
| Latencia | P95 menor de 3 s en metadatos; se excluye la primera carga de un catálogo de tablas, que depende del INE | Métrica `ine.api.duration` |
| Carga sobre el INE | 5 peticiones simultáneas por réplica como máximo | Prueba automática |
| Escalado | De 0 a varias réplicas sin afinidad | Prueba de HTTP sin sesión |
| Observabilidad | Duración, errores por endpoint y aciertos de caché | `ine.api.duration`, `ine.api.errors`, `ine.cache.requests` |
| Frescura | Datos siempre del momento | Prueba automática |
| Reproducibilidad | Dependencias fijadas | `packages.lock.json` y restauración bloqueada |

Los dos primeros son objetivos del servicio alojado: todavía no se han medido.

## 9. Alojamiento en Azure

Destino: Azure Container Apps, con Azure Container Registry, Application Insights, identidad administrada y Microsoft Entra ID. La guía paso a paso está en el [README](../README.md#desplegar-en-azure).

- **A1.** El despliegue tiene dos fases, porque la aplicación necesita que su imagen exista: primero la base y después la aplicación.
- **A2.** El puerto (8080) es la única configuración obligatoria del contenedor.
- **A3.** El acceso externo sin Entra ID no se puede desplegar.
- **A4.** `/health` queda fuera de la autenticación; no muestra más que el estado y la versión.
- **A5.** El número mínimo de réplicas es un parámetro: 2 para alta disponibilidad, 0 para que no consuma cómputo en reposo.
- **A6.** La guía explica antes del primer paso el coste, el acceso, los permisos y qué clientes pueden conectarse, e incluye cómo comprobarlo, actualizarlo y borrarlo.

**Restricción conocida.** Entra ID no admite el registro automático de clientes OAuth. En esta versión, el cliente envía un token obtenido con Azure CLI, que caduca en torno a una hora. El inicio de sesión interactivo está en la hoja de ruta.

## 10. Pruebas

| Nivel | Qué cubre | Cuándo |
|---|---|---|
| Automáticas con INE simulado por HTTP | Cadena de cinco pasos, lotes, filtros, periodos, errores, reintentos, tiempos, caché, concurrencia y búsqueda | En cada cambio |
| Protocolo | El ejecutable real con el cliente MCP oficial, por `stdio` y HTTP; límites, origen y `/health` | En cada cambio |
| API real del INE | IPC nacional, tasa de paro de una provincia e identificadores inexistentes | Cada lunes y a mano |
| Imagen y plantilla | La imagen arranca y responde; la plantilla compila | En cada cambio |

El INE simulado reproduce sus rarezas (500 ante filtros erróneos, 200 con `status`), porque son lo que rompe la integración.

## 11. Criterios de aceptación

| # | Criterio | Estado |
|---|---|---|
| 1 | Un cliente local se conecta por `stdio` y ve cinco herramientas | Cumplido |
| 2 | Un cliente se conecta a `/mcp` por Streamable HTTP | Cumplido en local |
| 3 | La búsqueda devuelve operaciones del catálogo real | Cumplido |
| 4 | Los cinco pasos funcionan con una operación real | Cumplido: IPC y EPA |
| 5 | Los datos llevan observaciones, filtros y URL oficial | Cumplido |
| 6 | Un identificador erróneo produce un error estructurado | Cumplido con la API real |
| 7 | `/health` es independiente de `/mcp` | Cumplido |
| 8 | Hay pruebas e imagen Docker reproducible | Cumplido |
| 9 | El explorador de la demo llama a las cinco herramientas sin clave | Cumplido con la API real |
| 10 | El chat de la demo responde a las preguntas de referencia y cita la fuente | **Pendiente**: probado con una API de Claude simulada, no con la real |
| 11 | La guía de Azure funciona de principio a fin | **Pendiente**: la plantilla compila, pero no se ha desplegado |
| 12 | La documentación cubre clientes, Azure, límites y atribución | Cumplido |

## 12. Riesgos

| Riesgo | Respuesta |
|---|---|
| El asistente elige una tabla o un filtro equivocados | Descripciones que piden comprobar serie, unidad y periodo; enlace para contrastar |
| El INE sustituye una tabla y el asistente usa la antigua | Vigencia en el listado, aviso cuando no hay datos recientes e indicación de advertir si el periodo no lo es |
| El INE cambia la API sin aviso | Prueba semanal contra la API real |
| El INE limita las peticiones | Concurrencia limitada, caché y respeto del 429 |
| Cambia el protocolo MCP | SDK oficial con versión fijada y actualizaciones propuestas por Dependabot |
| Alguien lo confunde con un servicio del INE | «No oficial» en el nombre visible, el README y la demo |

## 13. Hoja de ruta

Por orden de valor:

1. Desplegar la guía de Azure en una suscripción real y corregir lo que aparezca.
2. Medir con preguntas reales si el asistente elige bien la tabla: 20 o 30 preguntas con respuesta conocida.
3. Admitir las tablas *tpx*, que hoy no se pueden consultar.
4. Inicio de sesión interactivo con Entra ID (metadatos de recurso protegido de OAuth y cliente registrado).
5. Publicar la imagen en GitHub Container Registry y el servidor como herramienta de .NET en NuGet, para no tener que compilarlo.

## Anexo A. Cambios respecto a la versión 1

### Correcciones

| Versión 1 | Versión 2 | Motivo |
|---|---|---|
| `VALORES_GRUPOSTABLA…?det=1` | `det=0` | Con `det=1` falta `FK_Variable`, necesario para filtrar |
| Reintentar los errores 5xx | Solo 502, 503 y 504 | El INE usa el 500 para identificadores erróneos |
| No menciona el error con HTTP 200 | Se detecta el campo `status` | Una consulta demasiado grande parecería vacía |
| Tabla de ejemplo 50902 | 76125 | La 50902 ya no figura en el catálogo del IPC |
| 5 peticiones simultáneas por herramienta | 5 por proceso | Varias llamadas a la vez multiplicaban la carga |
| Caché de datos según «la política del producto» | Los datos no se guardan | Cierra una ambigüedad y garantiza la frescura |
| URL pública con `/jaxi/` | `/jaxiT3/` | Es la que usa el servidor oficial; ambas responden |
| Key Vault entre los recursos | Se retira | No hay secretos que guardar |

### Decisiones cerradas

| Pregunta abierta | Decisión |
|---|---|
| ¿Endpoint interno o público? | Interno por defecto; público solo con Entra ID |
| ¿SSE heredado? | No |
| ¿Cómo tratar respuestas grandes? | Se rechazan con instrucciones, sin recortarlas |
| ¿Licencia? | MIT |

### Añadidos

Demo de chat (4.6), comportamiento comprobado de la API (5.1), control de origen y límites concretos (7), despliegue en dos fases (9), estado de cada criterio (11) y hoja de ruta (13).
