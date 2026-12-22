# ine-mcp-dotnet

<a href="https://github.com/ai-2you/ine-mcp-dotnet/actions/workflows/ci.yml" target="_blank" rel="noopener noreferrer"><img src="https://github.com/ai-2you/ine-mcp-dotnet/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
[![Licencia: MIT](https://img.shields.io/badge/licencia-MIT-blue.svg)](LICENSE)

Servidor <a href="https://modelcontextprotocol.io" target="_blank" rel="noopener noreferrer">MCP</a> en .NET para consultar las estadísticas oficiales de España. Conecta un asistente (Claude, Codex, Copilot en VS Code, OpenClaw, Hermes, OpenCode…) con la API pública del Instituto Nacional de Estadística (INE): preguntas en lenguaje natural y recibes las cifras publicadas, con su periodo y el enlace a la tabla de origen.

*Unofficial .NET MCP server for Spain's National Statistics Institute (INE). Five read-only tools over the INE public API, `stdio` and Streamable HTTP, Docker image and Azure Container Apps template. Documentation is in Spanish.*

> **Proyecto no oficial.** No lo ha hecho el INE, ni participa en él ni lo avala. El servidor oficial, en Python, es <a href="https://github.com/es-ine/mcp" target="_blank" rel="noopener noreferrer">es-ine/mcp</a>. Este ofrece las mismas cinco herramientas para quien trabaja con .NET y Azure.

**Contenido:** [Empezar](#empezar) · [Demo](#demo-un-chat-para-probarlo) · [Conectar tu cliente](#conectar-tu-cliente) · [Herramientas](#herramientas) · [Desplegar en Azure](#desplegar-en-azure) · [Configuración](#configuración) · [Límites](#límites-conocidos) · [Desarrollo](#desarrollo) · [Licencia y datos](#licencia-y-atribución-de-los-datos)

## Qué puedes preguntar

- «Dame las últimas cuatro tasas trimestrales de paro de los hombres en Murcia.»
- «¿Cuál fue la evolución del IPC en Madrid durante el último año?»
- «¿Qué tablas de la EPA desglosan el paro por edad y sexo?»

## Empezar

Necesitas el <a href="https://dotnet.microsoft.com/download/dotnet/10.0" target="_blank" rel="noopener noreferrer">SDK de .NET 10</a>. La API del INE es pública y no pide clave.

```bash
git clone https://github.com/ai-2you/ine-mcp-dotnet.git
```

```bash
cd ine-mcp-dotnet
```

```bash
dotnet publish src/IneMcpServer -c Release -o publish
```

El servidor queda en `publish/IneMcpServer.dll`. Por defecto habla `stdio`: no lo arrancas tú, lo lanza el cliente MCP. Sigue en [Conectar tu cliente](#conectar-tu-cliente) o pruébalo antes con la demo.

### Con Docker

La imagen arranca en modo HTTP, en `http://localhost:8080/mcp`:

```bash
docker build -t ine-mcp-dotnet .
```

```bash
docker run --rm -p 127.0.0.1:8080:8080 ine-mcp-dotnet
```

El servidor no lleva autenticación propia. Por eso el puerto solo se abre en tu equipo; para exponerlo, sigue la [guía de Azure](#desplegar-en-azure) o ponlo detrás de un proxy que autentique.

## Demo: un chat para probarlo

Una página local con dos vistas:

- **Chat**: preguntas a Claude, que responde con el servidor MCP conectado. Cada consulta al INE se puede desplegar para ver qué se ha pedido y qué ha llegado.
- **Herramientas**: llamas a las cinco herramientas a mano. No necesita ninguna clave.

```bash
dotnet run --project demo/IneMcpDemo
```

Abre <a href="http://localhost:5080" target="_blank" rel="noopener noreferrer">http://localhost:5080</a>. El chat necesita credenciales de la <a href="https://platform.claude.com" target="_blank" rel="noopener noreferrer">API de Claude</a>, que se factura aparte: define `ANTHROPIC_API_KEY` antes de arrancar o inicia sesión con `ant auth login`. La clave se queda en el proceso local; el navegador nunca la recibe.

![Vista Herramientas de la demo con la tasa de paro de los hombres en Murcia](docs/img/demo-herramientas.png)

| Variable | Para qué |
|---|---|
| `ANTHROPIC_MODEL` | Usar otro modelo de Claude (por defecto, `claude-opus-5-6`) |
| `MCP_URL` | Probar un servidor remoto en lugar del local, por ejemplo el de Azure |
| `MCP_TOKEN` | Token de acceso de ese servidor, si está protegido |

La demo es solo para uso local. No la publiques en Internet: cualquiera que la abriera gastaría tu cuenta de Claude.

## Conectar tu cliente

Sustituye `/ruta/a` por la ruta absoluta del repositorio. En Windows sirve con barras normales: `C:/proyectos/ine-mcp-dotnet/publish/IneMcpServer.dll`. El comando es el mismo en todos los clientes; cambian el archivo y el formato. Apunta al archivo publicado y no uses `dotnet run`, que puede escribir mensajes de compilación en el canal del protocolo.

**Claude Code**

```bash
claude mcp add ine -- dotnet /ruta/a/ine-mcp-dotnet/publish/IneMcpServer.dll
```

**Claude Desktop**, en `claude_desktop_config.json`:

```json
{
  "mcpServers": {
    "ine": {
      "command": "dotnet",
      "args": ["/ruta/a/ine-mcp-dotnet/publish/IneMcpServer.dll"]
    }
  }
}
```

**Codex**, en `~/.codex/config.toml`:

```toml
[mcp_servers.ine]
command = "dotnet"
args = ["/ruta/a/ine-mcp-dotnet/publish/IneMcpServer.dll"]
```

**VS Code**, en `.vscode/mcp.json`:

```json
{
  "servers": {
    "ine": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["/ruta/a/ine-mcp-dotnet/publish/IneMcpServer.dll"]
    }
  }
}
```

**<a href="https://docs.openclaw.ai/tools/mcp" target="_blank" rel="noopener noreferrer">OpenClaw</a>**:

```bash
openclaw mcp add ine --command dotnet --arg /ruta/a/ine-mcp-dotnet/publish/IneMcpServer.dll
```

Queda guardado en `~/.openclaw/openclaw.json`, dentro de `mcp.servers`. Compruébalo con el Gateway parado:

```bash
openclaw mcp doctor ine --probe
```

**<a href="https://hermes-agent.nousresearch.com/docs/user-guide/features/mcp" target="_blank" rel="noopener noreferrer">Hermes Agent</a>**, en `~/.hermes/config.yaml`:

```yaml
mcp_servers:
  ine:
    command: "dotnet"
    args: ["/ruta/a/ine-mcp-dotnet/publish/IneMcpServer.dll"]
```

Compruébalo y abre una sesión nueva. Si instalaste Hermes con `pip`, necesitas el paquete `hermes-agent[mcp]`:

```bash
hermes mcp test ine
```

**<a href="https://opencode.ai/docs/mcp-servers" target="_blank" rel="noopener noreferrer">OpenCode</a>** 1.x, en el `opencode.json` de tu proyecto:

```json
{
  "$schema": "https://opencode.ai/config.json",
  "mcp": {
    "ine": {
      "type": "local",
      "command": ["dotnet", "/ruta/a/ine-mcp-dotnet/publish/IneMcpServer.dll"],
      "enabled": true
    }
  }
}
```

En OpenCode 2 los servidores van un nivel más adentro, en `mcp.servers`, y no se usa `enabled`.

### Por HTTP

Si lo tienes en marcha por HTTP, usa la URL en lugar del comando:

| Cliente | Configuración |
| --- | --- |
| Claude Code | `claude mcp add --transport http ine http://localhost:8080/mcp` |
| OpenClaw | `openclaw mcp add ine --url http://localhost:8080/mcp --transport streamable-http` |
| Hermes Agent | `url: "http://localhost:8080/mcp"` en lugar de `command` y `args` |
| OpenCode | `"type": "remote"` y `"url": "http://localhost:8080/mcp"` en lugar de `command` |

En OpenClaw no omitas `--transport streamable-http`: sin él usa SSE, que este servidor no ofrece.

## Herramientas

Son de solo lectura y forman una cadena: cada una devuelve los identificadores que pide la siguiente.

| Paso | Herramienta | Qué hace |
|---|---|---|
| 1 | `ine_select_operation` | Busca operaciones estadísticas (IPC, EPA, Padrón…) |
| 2 | `ine_select_multiple_tables` | Lista las tablas de una o varias operaciones, con su periodicidad y última actualización |
| 3 | `ine_select_multiple_table_groups` | Devuelve las dimensiones de una o varias tablas: sexo, edad, provincia… |
| 4 | `ine_select_multiple_values` | Devuelve los valores de esas dimensiones, cada uno con su filtro ya construido |
| 5 | `ine_select_multiple_table_data` | Obtiene las cifras, por últimos periodos o por fechas |

Los datos se piden siempre al INE en el momento; solo se guardan en memoria los catálogos y los metadatos. Parámetros, respuestas y códigos de error: [docs/herramientas.md](docs/herramientas.md).

## Desplegar en Azure

La plantilla [infra/main.bicep](infra/main.bicep) lo aloja en Azure Container Apps.

> La plantilla compila y el script de Entra ID está probado con una CLI simulada, pero **nadie ha ejecutado todavía esta guía completa en una suscripción real**. Si algo falla, abre una incidencia.

### Antes de empezar: qué tener en cuenta

| Asunto | Lo que debes saber |
|---|---|
| **¿Lo necesitas?** | Para uso personal, `stdio` en tu equipo es más simple y gratis. Azure compensa si lo van a usar varias personas u otras aplicaciones. |
| **Acceso** | Los datos son públicos, pero un endpoint abierto lo puede agotar cualquiera, a tu costa y con tu cuota ante el INE. La plantilla se niega a publicarlo en Internet sin Microsoft Entra ID. |
| **Clientes** | Entra ID no admite el registro automático de clientes que usan muchos clientes MCP para iniciar sesión solos. Aquí el cliente envía un token que obtiene Azure CLI y que caduca en torno a una hora. Los clientes que no permiten añadir cabeceras no podrán conectarse. |
| **Coste** | Pagas las réplicas encendidas, el registro de contenedores (nivel Basic, cuota fija) y los registros de actividad. Con `minReplicas=0`, la aplicación no consume cómputo en reposo, pero la primera petición tarda más. El valor por defecto es 2, para alta disponibilidad: dos réplicas de 0,5 vCPU encendidas todo el mes suman unos 2,6 millones de vCPU-segundo, muy por encima de los 180.000 gratuitos. Calcula tu caso en la <a href="https://azure.microsoft.com/pricing/calculator/" target="_blank" rel="noopener noreferrer">calculadora de Azure</a>. |
| **Escalado** | El servidor no guarda estado, así que admite varias réplicas. La caché y los límites (5 peticiones simultáneas al INE, 120 por minuto e IP) son **de cada réplica**. |
| **Red** | Necesita salir a `servicios.ine.es` por HTTPS. Si tu red filtra la salida, permítelo. |
| **Región** | Elige una cercana. Las preguntas no contienen datos personales salvo que alguien los escriba; el servidor no registra los textos de búsqueda. |
| **Permisos** | En la suscripción: *Owner*, o *Contributor* más *User Access Administrator* (la plantilla asigna un rol). En Entra ID: poder registrar aplicaciones. |

### Paso 1. Prepara la sesión

Lo más cómodo es <a href="https://shell.azure.com" target="_blank" rel="noopener noreferrer">Azure Cloud Shell</a> en modo **Bash**: ya trae Azure CLI y Git, y no hace falta Docker. En tu equipo necesitas Azure CLI, Bash e iniciar sesión con `az login`.

```bash
git clone https://github.com/ai-2you/ine-mcp-dotnet.git && cd ine-mcp-dotnet
```

Comprueba que estás en la suscripción correcta (se cambia con `az account set --subscription <id>`):

```bash
az account show --query "{suscripcion:name, inquilino:tenantId}" -o table
```

```bash
RG=rg-ine-mcp; REGION=westeurope; TAG=1.0.0
```

Las variables se pierden al cerrar la sesión: si vuelves más tarde, defínelas otra vez.

### Paso 2. Activa los servicios y crea el grupo de recursos

```bash
for p in Microsoft.App Microsoft.ContainerRegistry Microsoft.OperationalInsights Microsoft.Insights Microsoft.ManagedIdentity; do az provider register --namespace $p --wait; done
```

```bash
az group create --name $RG --location $REGION
```

### Paso 3. Crea la base

Registro de contenedores, entorno, registros de actividad e identidad. Todavía no crea la aplicación, porque falta su imagen.

```bash
ACR=$(az deployment group create --resource-group $RG --template-file infra/main.bicep --query properties.outputs.registryName.value -o tsv); echo $ACR
```

### Paso 4. Construye la imagen en Azure

```bash
az acr build --registry $ACR --image ine-mcp-dotnet:$TAG .
```

Si responde `TasksOperationsNotAllowed`, tu suscripción no puede construir en la nube; suele pasar en las de prueba o con créditos gratuitos. Hazlo en un equipo con Docker:

```bash
az acr login --name $ACR && docker build --platform linux/amd64 -t $ACR.azurecr.io/ine-mcp-dotnet:$TAG . && docker push $ACR.azurecr.io/ine-mcp-dotnet:$TAG
```

### Paso 5. Registra la aplicación en Entra ID

El script [infra/entra.sh](infra/entra.sh) crea el registro que protege el endpoint. No genera ningún secreto.

```bash
APP_ID=$(bash infra/entra.sh ine-mcp); echo $APP_ID
```

Guarda ese identificador: lo necesitarán los clientes.

### Paso 6. Despliega la aplicación

```bash
URL=$(az deployment group create --resource-group $RG --template-file infra/main.bicep --parameters deployApp=true externalIngress=true entraClientId=$APP_ID imageTag=$TAG minReplicas=0 --query properties.outputs.mcpUrl.value -o tsv); echo $URL
```

Quita `minReplicas=0` si prefieres dos réplicas siempre encendidas.

### Paso 7. Compruébalo

Está vivo. Debe responder `"status":"ok"`:

```bash
curl -s ${URL%/mcp}/health
```

Está protegido. Sin token debe responder `401`:

```bash
curl -s -o /dev/null -w "%{http_code}\n" -X POST $URL
```

Funciona con token. Debe listar las cinco herramientas:

```bash
TOKEN=$(az account get-access-token --resource api://$APP_ID --query accessToken -o tsv)
```

```bash
curl -s $URL -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" -H "Accept: application/json, text/event-stream" -d '{"jsonrpc":"2.0","id":1,"method":"tools/list"}'
```

### Paso 8. Conecta los clientes

Cada persona necesita Azure CLI con la sesión iniciada en tu organización.

**Claude Code** pide un token nuevo en cada conexión con `headersHelper`. En `.mcp.json`, con tu URL y tu identificador:

```json
{
  "mcpServers": {
    "ine": {
      "type": "http",
      "url": "https://<tu-aplicación>/mcp",
      "headersHelper": "az account get-access-token --resource api://<APP_ID> --query \"{Authorization: join(' ', ['Bearer', accessToken])}\" -o json"
    }
  }
}
```

**Codex** lee el token de una variable de entorno, que hay que renovar cuando caduque:

```toml
[mcp_servers.ine]
url = "https://<tu-aplicación>/mcp"
bearer_token_env_var = "INE_MCP_TOKEN"
```

**VS Code** lo pide al conectar, en `.vscode/mcp.json`:

```json
{
  "inputs": [{ "id": "token", "type": "promptString", "description": "Token de Azure CLI", "password": true }],
  "servers": {
    "ine": {
      "type": "http",
      "url": "https://<tu-aplicación>/mcp",
      "headers": { "Authorization": "Bearer ${input:token}" }
    }
  }
}
```

**OpenClaw**, **Hermes** y **OpenCode** leen el token de la variable `INE_MCP_TOKEN`, que también hay que renovar cuando caduque.

OpenClaw, en `~/.openclaw/openclaw.json`:

```json
{
  "mcp": {
    "servers": {
      "ine": {
        "url": "https://<tu-aplicación>/mcp",
        "transport": "streamable-http",
        "headers": { "Authorization": "Bearer ${INE_MCP_TOKEN}" }
      }
    }
  }
}
```

Hermes, en `~/.hermes/config.yaml`, con la variable en `~/.hermes/.env`:

```yaml
mcp_servers:
  ine:
    url: "https://<tu-aplicación>/mcp"
    headers:
      Authorization: "Bearer ${INE_MCP_TOKEN}"
```

OpenCode 1.x, en `opencode.json`:

```json
{
  "mcp": {
    "ine": {
      "type": "remote",
      "url": "https://<tu-aplicación>/mcp",
      "oauth": false,
      "headers": { "Authorization": "Bearer {env:INE_MCP_TOKEN}" }
    }
  }
}
```

También puedes probarlo con el **chat de la demo**, desde tu equipo y con `URL` y `TOKEN` definidos:

```bash
MCP_URL=$URL MCP_TOKEN=$TOKEN dotnet run --project demo/IneMcpDemo
```

### Paso 9. Limita quién entra (recomendado)

Hasta aquí puede entrar cualquier cuenta de tu organización. Para admitir solo a quien elijas:

```bash
az ad sp update --id $APP_ID --set appRoleAssignmentRequired=true
```

Después asigna personas o grupos en el portal: **Entra ID → Aplicaciones empresariales → ine-mcp → Usuarios y grupos**.

### Mantenimiento

**Ver los registros:**

```bash
az containerapp logs show --name inemcp --resource-group $RG --follow
```

Las métricas propias (duración, errores por endpoint y aciertos de caché) están en Application Insights, en el recurso `inemcp-insights`.

**Actualizar:** trae los cambios, cambia `TAG` a un número nuevo y repite los pasos 4 y 6. Container Apps mantiene la versión anterior hasta que la nueva responde.

**Borrarlo todo.** El primer comando elimina el grupo de recursos completo, así que no lo uses si guardas ahí otras cosas:

```bash
az group delete --name $RG
```

```bash
az ad app delete --id $APP_ID
```

### Si algo falla

| Síntoma | Causa probable |
|---|---|
| `401` con token | El token ha caducado o no es para esta aplicación. Pega el token en <a href="https://jwt.ms" target="_blank" rel="noopener noreferrer">https://jwt.ms</a>: `aud` debe ser tu `APP_ID` e `iss` debe acabar en `/v2.0`. Si acaba de crearse el registro, espera unos minutos. |
| `AADSTS65001` al pedir el token | Falta autorizar a Azure CLI. Pasa si el registro no se creó con `infra/entra.sh`. |
| `403` al conectar desde una web | El origen no está permitido. Añádelo como variable `Ine__AllowedOrigins__0`; el servidor no envía cabeceras CORS, así que un cliente de navegador necesita además configurarlas en Container Apps. |
| La primera petición tarda | Es el arranque desde cero réplicas. Usa `minReplicas=1`. |
| `INE_UNAVAILABLE` o `INE_TIMEOUT` | El INE no responde o tu red bloquea `servicios.ine.es`. |

### Otras formas de alojarlo

- **Solo para otras aplicaciones del mismo entorno:** despliega con `externalIngress=false`, sin Entra ID. No será accesible desde tu equipo ni desde la red corporativa.
- **Solo desde la red corporativa:** hace falta un entorno de Container Apps interno, unido a tu red virtual. La plantilla no lo incluye; parte de la <a href="https://learn.microsoft.com/azure/container-apps/vnet-custom" target="_blank" rel="noopener noreferrer">guía de Microsoft</a>.
- **App Service:** la misma imagen funciona como contenedor en el puerto 8080. Configura tú la autenticación.

## Configuración

Se cambia con variables de entorno o en `appsettings.json`.

| Variable | Por defecto | Qué controla |
|---|---|---|
| `MCP_TRANSPORT` | `stdio` (`http` en Docker) | Transporte. También `--stdio` y `--http` |
| `ASPNETCORE_HTTP_PORTS` | `8080` en Docker | Puerto HTTP |
| `Ine__MaxConcurrency` | `5` | Peticiones simultáneas al INE, por proceso |
| `Ine__AttemptTimeoutSeconds` | `40` | Espera máxima de cada intento |
| `Ine__TotalTimeoutSeconds` | `90` | Espera máxima, reintentos incluidos |
| `Ine__MaxRetries` | `2` | Reintentos ante fallos pasajeros |
| `Ine__CatalogCacheMinutes` | `360` | Caché de operaciones y tablas |
| `Ine__MetadataCacheMinutes` | `15` | Caché de grupos y valores |
| `Ine__CacheSizeMegabytes` | `128` | Tamaño máximo de la caché |
| `Ine__MaxDataCharacters` | `100000` | Tamaño máximo de una respuesta de datos |
| `Ine__RequestsPerMinute` | `120` | Peticiones HTTP por minuto e IP |
| `Ine__AllowedOrigins__0`, `__1`… | ninguno | Orígenes web admitidos, además de los locales |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | sin valor | Activa la telemetría de Azure Monitor (solo en HTTP) |

## Límites conocidos

- **El modelo puede elegir mal.** El servidor devuelve cifras del INE sin tocarlas, pero la tabla y los filtros los escoge el asistente. Contrasta lo importante con la tabla enlazada.
- **Tablas sin dimensiones publicadas.** Algunas (las de tipo *tpx*, como la 33387) usan otro sistema de filtros y el servidor responde `INE_TABLE_NOT_FOUND`, aunque existan en la web.
- **Tablas sustituidas.** El INE cuenta los «últimos periodos» desde hoy. Una tabla que ya no se actualiza no devuelve nada así; hay que pedirla por fechas.
- **Respuestas grandes.** Se rechazan con una explicación en lugar de recortarse, para no dar por completos unos datos parciales.
- **Lentitud del INE.** El catálogo de tablas de la EPA puede tardar unos 20 segundos la primera vez; después queda en caché.

## Desarrollo

```bash
dotnet test
```

Las pruebas usan un INE simulado y no necesitan red. Para comprobar también la API real, en Bash:

```bash
INE_LIVE_TESTS=1 dotnet test --filter Category=Live
```

```text
src/IneMcpServer/      servidor MCP
tests/                 pruebas
demo/IneMcpDemo/       chat y explorador de herramientas
infra/                 plantilla de Azure y registro en Entra ID
docs/                  PRD y referencia de las herramientas
```

El diseño y sus motivos están en el [PRD](docs/PRD.md). Para colaborar, lee [CONTRIBUTING.md](CONTRIBUTING.md); para avisar de una vulnerabilidad, [SECURITY.md](SECURITY.md).

## Licencia y atribución de los datos

El **código** se publica con licencia [MIT](LICENSE): puedes usarlo, modificarlo y venderlo, siempre que conserves el aviso de licencia. No contiene código del servidor oficial, que tiene licencia EUPL-1.2.

Los **datos** son del INE y no los cubre la MIT. Salvo que se indique otra cosa, el INE los publica con licencia CC BY 4.0. Según sus <a href="https://www.ine.es/dyngs/AYU/index.htm?cid=125" target="_blank" rel="noopener noreferrer">condiciones de reutilización</a>, si los difundes debes:

- citar la fuente: «Fuente: Sitio web del INE: www.ine.es» o, si los has tratado, «Elaboración propia con datos extraídos del sitio web del INE: www.ine.es»;
- indicar la fecha de la última actualización, si consta en el original;
- no dar a entender que el INE participa en tu trabajo o lo apoya.
