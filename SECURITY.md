# Seguridad

## Avisar de una vulnerabilidad

No abras una incidencia pública. Usa **Security → Report a vulnerability** en la página del repositorio en GitHub e indica la versión, los pasos para reproducirla y sus consecuencias. Solo se mantiene la última versión publicada.

> Para quien administra el repositorio: ese botón aparece al activar *Private vulnerability reporting* en la configuración de seguridad de GitHub.

## Qué protege el servidor

- Solo lee, y solo llama a la dirección configurada de la API del INE. Ninguna herramienta acepta URL, y las redirecciones no se siguen.
- Valida los identificadores, los filtros y el tamaño de los lotes antes de llamar al INE.
- Limita las peticiones por minuto e IP, las simultáneas al INE y el tamaño de las respuestas.
- Rechaza peticiones de navegadores desde orígenes no autorizados.
- No registra las consultas ni las cabeceras. Los fallos internos no muestran detalles al cliente.
- La imagen Docker no se ejecuta como administrador.

## Qué depende de quien lo despliega

- **El servidor no autentica.** No publiques `/mcp` en Internet sin algo delante que lo haga. La plantilla de Azure exige Microsoft Entra ID para el acceso externo.
- Si está detrás de un proxy, activa `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` para limitar por la IP del cliente. No lo actives si el servidor recibe conexiones directas, porque el cliente podría falsear su IP.
- `Ine__BaseUrl` decide a dónde llama el servidor. Protégela como el resto de la configuración.
- La demo es para uso local y usa tus credenciales de Claude. No la publiques.
