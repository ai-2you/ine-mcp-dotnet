# Cómo colaborar

Las incidencias y las propuestas de cambio son bienvenidas, en español o en inglés.

## Informar de un error

Incluye la pregunta o la llamada, el identificador de la tabla y la respuesta completa. Si las cifras no cuadran, comprueba antes la tabla en la web del INE con el enlace `tableUrl`: si allí tampoco cuadran, el problema es del dato y hay que comunicárselo al INE.

Para vulnerabilidades, sigue [SECURITY.md](SECURITY.md).

## Proponer un cambio

1. Para cambios grandes o que afecten al contrato de las herramientas, abre antes una incidencia.
2. Crea una rama y haz el cambio con sus pruebas.
3. Ejecuta `dotnet test`. Los avisos del compilador cuentan como errores.
4. Si cambias parámetros, respuestas o códigos de error, actualiza [docs/herramientas.md](docs/herramientas.md).
5. Si cambias dependencias, incluye los `packages.lock.json` actualizados.

Si tocas el cliente del INE, comprueba también la API real con `INE_LIVE_TESTS=1 dotnet test --filter Category=Live`. Son pocas peticiones; no las pongas en bucle.

## Reglas del proyecto

- El servidor solo lee, y solo llama a la API del INE.
- Las cifras se entregan como llegan. Nada se completa, estima ni redondea.
- Un fallo del INE nunca se presenta como falta de datos.
- En la documentación, los enlaces externos se escriben con `<a href="…" target="_blank" rel="noopener noreferrer">` para que se abran en una ventana nueva. GitHub lo ignora; otros visores lo respetan.
- No copies código del servidor oficial <a href="https://github.com/es-ine/mcp" target="_blank" rel="noopener noreferrer">es-ine/mcp</a>: su licencia es EUPL-1.2 y la de este proyecto, MIT.

Al enviar un cambio aceptas que se publique con la [licencia MIT](LICENSE).
