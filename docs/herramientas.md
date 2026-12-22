# Referencia de las herramientas

Contrato de las cinco herramientas MCP. Todas son de solo lectura. Los identificadores se pasan como texto, y las respuestas llegan como JSON en un bloque de texto.

## Cadena completa

Para «las últimas cuatro tasas de paro de los hombres en Murcia»:

| Paso | Llamada | Lo que interesa de la respuesta |
|---|---|---|
| 1 | `ine_select_operation(queries: ["EPA", "paro"])` | operación `EPA` |
| 2 | `ine_select_multiple_tables(operationIds: ["EPA"], queries: ["tasas paro provincia"])` | tabla `65349`, trimestral |
| 3 | `ine_select_multiple_table_groups(tableIds: ["65349"])` | grupos `133293` (Tasas), `133294` (Sexo), `133295` (Provincias) |
| 4 | `ine_select_multiple_values(tableId: "65349", groupIds: ["133293", "133294", "133295"], queries: ["Tasa de paro", "Hombres", "Murcia"])` | filtros `3:283910`, `18:452`, `115:31` |
| 5 | `ine_select_multiple_table_data(tableId: "65349", tv: ["3:283910", "18:452", "115:31"], lastPeriods: 4)` | una serie con cuatro observaciones |

Si ya se conoce la tabla, se empieza en el paso 3. El ID de una tabla es el parámetro `t` de su dirección en la web del INE.

## Parámetros

### `ine_select_operation`

| Parámetro | Tipo | Por defecto | Notas |
|---|---|---|---|
| `queries` | texto[] | todo el catálogo | Hasta 15 términos de 100 caracteres. No distingue mayúsculas ni tildes |
| `limit` | entero | 25 | 1 a 500 |

Devuelve `total`, `matches` y `operations[]` con `id`, `code`, `name` y `description`. Un código o ID exacto va siempre primero.

### `ine_select_multiple_tables`

| Parámetro | Tipo | Por defecto | Notas |
|---|---|---|---|
| `operationIds` | texto[] | obligatorio | IDs o códigos (`EPA`). Hasta 10 |
| `queries` | texto[] | sin filtro | Busca en el nombre de la tabla |
| `limit` | entero | 100 | Por operación, 1 a 500 |

Cada tabla lleva `id`, `name`, `code`, `periodicity`, `startYear`, `endDate` y `lastUpdated`. Los campos sin valor se omiten. Varias tablas pueden tener el mismo nombre: conviene la que no tiene `endDate` y tiene `lastUpdated` reciente.

### `ine_select_multiple_table_groups`

| Parámetro | Tipo | Notas |
|---|---|---|
| `tableIds` | texto[] | Obligatorio. Hasta 10 |

Devuelve `tableUrl` y `groups[]` con `id` y `name`.

### `ine_select_multiple_values`

| Parámetro | Tipo | Por defecto | Notas |
|---|---|---|---|
| `tableId` | texto | obligatorio | |
| `groupIds` | texto[] | obligatorio | Grupos de esa tabla. Hasta 10 |
| `queries` | texto[] | sin filtro | Se aplica a todos los grupos |
| `limit` | entero | 100 | Por grupo, 1 a 500 |

Cada valor lleva `id`, `name`, `code` y **`filter`**, que se copia tal cual en el paso 5. Tiene la forma `variable:valor`, y la variable **no** es el ID del grupo.

### `ine_select_multiple_table_data`

| Parámetro | Tipo | Por defecto | Notas |
|---|---|---|---|
| `tableId` | texto | obligatorio | |
| `tv` | texto[] | sin filtro | Hasta 50 filtros. `18:` pide todos los valores de la variable 18 |
| `lastPeriods` | entero | 1 | 1 a 500, contados desde hoy |
| `dateFrom`, `dateTo` | `AAAA-MM-DD` | ninguno | Incompatibles con `lastPeriods`. `dateTo` necesita `dateFrom` |

Varios filtros de la misma variable se suman (hombres **o** mujeres); los de variables distintas se cruzan (hombres **y** Murcia).

Las series llegan como las entrega el INE, de la observación más reciente a la más antigua. Las que no tienen datos en el periodo se omiten con un aviso.

## Respuestas

```json
{
  "data": { "seriesCount": 1, "observations": 4, "series": [] },
  "source": {
    "api": "https://servicios.ine.es/wstempus/js/ES",
    "institute": "Instituto Nacional de Estadística",
    "operationId": "293",
    "operationName": "Encuesta de Población Activa (EPA)",
    "tableId": "65349",
    "tableName": "Tasas de actividad, paro y empleo por provincia y sexo",
    "tableLastUpdated": "2026-10-27",
    "tableUrl": "https://www.ine.es/jaxiT3/Tabla.htm?t=65349",
    "filters": ["3:283910", "18:452", "115:31"],
    "period": "últimos 4 periodos"
  },
  "warnings": [],
  "nextStep": "Answer with these figures only…"
}
```

La operación, el nombre de la tabla y su fecha solo aparecen si esa réplica ha listado antes la tabla (paso 2). El ID, la URL, los filtros y el periodo están siempre.

En las herramientas por lotes, `data.results[]` contiene un elemento por identificador, con `result` o con `error`. La llamada solo se marca como error MCP (`isError`) si fallan todos.

## Errores

```json
{
  "error": {
    "code": "INE_INVALID_FILTER",
    "message": "La tabla 65349 no admite estos filtros: 1:1.",
    "retryable": false,
    "identifier": "1:1",
    "nextStep": "Copy the 'filter' field of the values returned by ine_select_multiple_values for this table."
  }
}
```

`status`, `identifier` y `nextStep` se omiten si no aplican. `retryable` indica si tiene sentido repetir la misma llamada.

| Código | Significado | Repetir |
|---|---|---|
| `INVALID_ARGUMENT` | Un parámetro no cumple el formato o los límites | No |
| `INE_OPERATION_NOT_FOUND` | La operación no está en el catálogo | No |
| `INE_TABLE_NOT_FOUND` | La tabla no existe o la API no publica sus dimensiones | No |
| `INE_GROUP_NOT_FOUND` | El grupo no pertenece a la tabla; el mensaje lista los válidos | No |
| `INE_INVALID_FILTER` | La tabla no admite ese filtro | No |
| `INE_NO_DATA` | La consulta es correcta, pero no hay datos | No |
| `INE_RESPONSE_TOO_LARGE` | Demasiados datos: hay que filtrar más | No |
| `INE_RATE_LIMITED` | El INE limita las peticiones o hay demasiadas en espera | Sí |
| `INE_TIMEOUT` | El INE ha tardado demasiado | Sí |
| `INE_UNAVAILABLE` | No hay conexión con el INE o responde 502, 503 o 504 | Sí |
| `INE_UPSTREAM_ERROR` | El INE ha fallado o rechazado la petición sin motivo identificable | Según `retryable` |
| `INE_INVALID_RESPONSE` | El INE ha respondido algo que no se puede interpretar | Según `retryable` |
| `INTERNAL_ERROR` | Fallo de este servidor; el detalle queda en su registro | No |
