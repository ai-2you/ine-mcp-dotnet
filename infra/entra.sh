#!/usr/bin/env bash
# Registra en Microsoft Entra ID la aplicación que protege el endpoint MCP y escribe su
# identificador (entraClientId) en la salida estándar. Uso: bash infra/entra.sh [nombre]
set -euo pipefail

name="${1:-ine-mcp}"
azure_cli="04b07795-8ddb-461a-bbee-02f9e1bf7b46" # ID público de Azure CLI, igual en todos los inquilinos.

if [ -n "$(az ad app list --display-name "$name" --query "[?displayName=='$name'].appId" -o tsv)" ]; then
  echo "Ya existe una aplicación «$name» en Entra ID: usa otro nombre o su identificador." >&2
  exit 1
fi

# Una sola organización: no admite cuentas de fuera del inquilino.
app_id="$(az ad app create --display-name "$name" --sign-in-audience AzureADMyOrg --query appId -o tsv)"
object_id="$(az ad app show --id "$app_id" --query id -o tsv)"
scope_id="$(cat /proc/sys/kernel/random/uuid 2>/dev/null || uuidgen)"

patch() {
  az rest --method PATCH --uri "https://graph.microsoft.com/v1.0/applications/$object_id" \
    --headers "Content-Type=application/json" --body "$1"
}

# Tokens v2, porque main.bicep valida el emisor v2.0, y un permiso que los clientes puedan pedir.
scopes='"requestedAccessTokenVersion": 2, "oauth2PermissionScopes": [{
  "id": "'"$scope_id"'", "value": "access_as_user", "type": "User", "isEnabled": true,
  "adminConsentDisplayName": "Consultar el MCP del INE", "adminConsentDescription": "Permite usar el servidor MCP del INE.",
  "userConsentDisplayName": "Consultar el MCP del INE", "userConsentDescription": "Permite usar el servidor MCP del INE."}]'
patch '{"identifierUris": ["api://'"$app_id"'"], "api": {'"$scopes"'}}'

# Autoriza a Azure CLI a pedir tokens sin pantalla de consentimiento. Va aparte porque el
# permiso tiene que existir antes.
patch '{"api": {'"$scopes"', "preAuthorizedApplications": [{
  "appId": "'"$azure_cli"'", "delegatedPermissionIds": ["'"$scope_id"'"]}]}}'

az ad sp create --id "$app_id" --output none
echo "$app_id"
