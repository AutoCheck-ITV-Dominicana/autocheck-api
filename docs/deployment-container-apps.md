# Producción en Azure Container Apps

Destino aprobado por el equipo para el prototipo (RD-05 requiere registrar la excepción a App Service, RD-06). La [instancia B1](deployment-app-service.md) permanece disponible durante la transición. No eliminar recursos en esta entrega.

## 1. Identidad y permisos

Ejecutar una vez en Bash con Azure CLI, jq, Docker y gh autenticados. En GitHub, crear el environment `production` de `AutoCheck-ITV-Dominicana/autocheck-api`, restringido a la rama `main`, sin tags. Mantener las protecciones y revisión humana de main. Verificar en [OIDC](https://docs.github.com/en/actions/reference/security/oidc) la plantilla efectiva de la organización y del repositorio. Usar el subject exacto emitido para el environment `production`; no asumir que conserva el propietario anterior. Coordinar la actualización de la credencial existente sin imprimir tokens. No crear un secreto de cliente.

```bash
set -euo pipefail
SUB=$(az account show --subscription "Azure for Students" --query id -o tsv)
TENANT=$(az account show --subscription "$SUB" --query tenantId -o tsv)
RG=rg-autocheck-prod
APP=autocheck-api
ENVIRONMENT=cae-autocheck-prod
ID=id-autocheck-deploy
REPO=$(gh repo view --json nameWithOwner --jq .nameWithOwner)
[[ "$REPO" == "AutoCheck-ITV-Dominicana/autocheck-api" ]]
az account set --subscription "$SUB"
test "$(az account show --query tenantId -o tsv)" = "$TENANT"
GROUP="/subscriptions/$SUB/resourceGroups/$RG"
SCOPE="$GROUP/providers/Microsoft.App/containerApps/$APP"
ENV_SCOPE="$GROUP/providers/Microsoft.App/managedEnvironments/$ENVIRONMENT"
az identity create -g "$RG" -n "$ID" -l westus2 -o none
CLIENT=$(az identity show -g "$RG" -n "$ID" --query clientId -o tsv)
PID_AZ=$(az identity show -g "$RG" -n "$ID" --query principalId -o tsv)
read -rp 'Subject OIDC exacto emitido por GitHub para production: ' OIDC_SUBJECT
test -n "$OIDC_SUBJECT"
az identity federated-credential create -g "$RG" --identity-name "$ID" \
  -n github-autocheck-production --issuer https://token.actions.githubusercontent.com \
  --subject "$OIDC_SUBJECT" \
  --audiences api://AzureADTokenExchange -o none
az role definition create --role-definition "{
  \"Name\":\"AutoCheck ACA Deployer\",\"IsCustom\":true,
  \"Description\":\"Deploy AutoCheck API to ACA\",
  \"Actions\":[\"Microsoft.App/containerApps/read\",\"Microsoft.App/containerApps/write\",
    \"Microsoft.App/containerApps/revisions/read\",\"Microsoft.App/managedEnvironments/read\",
    \"Microsoft.App/managedEnvironments/join/action\"],
  \"AssignableScopes\":[\"$GROUP\"]
}" -o none
for scope in "$SCOPE" "$ENV_SCOPE"; do
  az role assignment create --assignee-object-id "$PID_AZ" --assignee-principal-type ServicePrincipal \
    --role "AutoCheck ACA Deployer" --scope "$scope" -o none
done
echo "AZURE_CLIENT_ID=$CLIENT"
```

El grupo delimita dónde se puede asignar el rol. Las asignaciones se limitan a la aplicación y a su entorno. El permiso de unión en el entorno evita LinkedAuthorizationFailed. Si ya existe el rol, actualizar su definición conservando su ID. Esperar la propagación de RBAC antes de probar.

## 2. Preparar GHCR y la primera revisión

GHCR requiere el nombre de imagen en minúsculas: el repositorio de GitHub conserva su capitalización, pero la imagen es `ghcr.io/autocheck-itv-dominicana/autocheck-api`.

1. En GitHub permitir Actions, escritura de paquetes solo al job de publicación y acceso del repositorio al paquete. Tras integrar el workflow, el primer push verde publica en GHCR. Si el paquete está privado, el pull anónimo fallará antes de migrar. Revisar el digest y el escaneo, vincular el paquete al repositorio y en Packages → autocheck-api → Package settings cambiar a Public una sola vez. La operación es irreversible. Usar solo imágenes auditadas.
2. Comprobar previamente que la BD es compatible con el digest inicial. Para esta transición elegir una versión ya compatible, sin DDL pendiente. Si faltan migraciones detener el corte y revisar SQL, respaldo y destino. No mezclar cambios de esquema con el arranque inicial de ACA.
3. En ACA conservar el runtime `ConnectionStrings__Postgres` limitado, Auth, SMTP, sandbox y firma mediante referencias a secretos. Configurar `MongoDb__ConnectionString`, `Gemini__ApiKey` mediante secretos, `Gemini__Model` y las salidas a Atlas. Verificar modo Single y probes HTTP en 8080 (startup/liveness `/health`, readiness `/health/ready`). El outbox usa SKIP LOCKED y entrega al menos una vez. Limitar el solapamiento de workers con B1.
4. Verificar que el override de ACA `/bin/sh -ec` aplica umask 077, escribe el PFX decodificado en la misma ruta que `Certificates__PfxPath` y termina con `exec dotnet AutoCheck.Api.dll`. Confirmar acceso del usuario sin privilegios y firma de prueba sin imprimir argumentos, contraseñas ni PFX. El chequeo siguiente solo comprueba la forma del comando. Docker local usa el ENTRYPOINT original sin override para `--migrate`.
5. Habilitar HTTPS y leer el FQDN **después** del cambio. Si la nueva revisión sigue arrancando, repetir solo las comprobaciones hasta que esté lista. No avanzar si falla una comprobación.

```bash
az containerapp ingress enable -g "$RG" -n "$APP" --type external \
  --target-port 8080 --transport auto --allow-insecure false -o none
FQDN=$(az containerapp show -g "$RG" -n "$APP" --query properties.configuration.ingress.fqdn -o tsv)
test -n "$FQDN"
API_URL="https://$FQDN"
echo "API_URL=$API_URL"
az containerapp show -g "$RG" -n "$APP" -o json | jq -e '
  .properties.configuration.ingress | .external and (.allowInsecure != true) and .targetPort == 8080'
az containerapp show -g "$RG" -n "$APP" -o json | jq -e '
  .properties.template.containers[] | select(.name=="api") |
  .command == ["/bin/sh","-ec"] and
  (.args | join(" ") | contains("umask") and contains("AUTOCHECK_SIGNING_PFX_B64")
    and contains("base64") and contains("exec dotnet") and contains("AutoCheck.Api.dll"))'
read -rp 'Digest GHCR aprobado (sha256:…): ' DIGEST
[[ "$DIGEST" =~ ^sha256:[a-f0-9]{64}$ ]]
IMAGE="ghcr.io/autocheck-itv-dominicana/autocheck-api@$DIGEST"
docker --config "$(mktemp -d)" pull "$IMAGE"
SUFFIX="init-$(date +%s)"
az containerapp update -g "$RG" -n "$APP" --container-name api --image "$IMAGE" --revision-suffix "$SUFFIX" \
  --min-replicas 1 --max-replicas 1 --cpu 0.5 --memory 1Gi \
  --set-env-vars Workers__Enabled=true Supabase__RealtimePrivate=true \
  AllowedOrigins=https://autocheck-fe-chi.vercel.app \
  Certificates__FrontendBaseUrl=https://autocheck-fe-chi.vercel.app \
  Certificates__PublicBaseUrl="$API_URL" -o none
REVISION=$(az containerapp show -g "$RG" -n "$APP" -o json | jq -er --arg image "$IMAGE" '
  .properties | select(any(.template.containers[]; .name=="api" and .image==$image)) | .latestRevisionName')
az containerapp revision show -g "$RG" -n "$APP" --revision "$REVISION" -o json | jq -e --arg image "$IMAGE" '
  .properties | .active == true and .runningState == "Running" and .healthState == "Healthy"
  and any(.template.containers[]; .name=="api" and .image==$image)'
curl -fsS "$API_URL/health" | jq -e '.status=="Healthy"'
curl -fsS "$API_URL/health/ready" | jq -e '.status=="Ready"'
```

## 3. Desvincular ACR exclusivamente de la aplicación

Solo tras verificar la imagen pública por digest, firma y salud. Confirmar que ninguna otra función en esta app necesita la identidad y que el rollback cuenta con una imagen GHCR compatible. El administrador hace esta operación para evitar que Azure exija al pipeline la asignación de la identidad vinculada (LinkedAuthorizationFailed). No se elimina ACR, la identidad, B1 ni otra aplicación.

```bash
REGISTRY_ID=$(az identity show -g "$RG" -n id-autocheck-registry --query id -o tsv)
test -n "$REGISTRY_ID"
az containerapp registry remove -g "$RG" -n "$APP" --server acrautocheckitvprod.azurecr.io -o none
az containerapp identity remove -g "$RG" -n "$APP" --user-assigned "$REGISTRY_ID" -o none
az containerapp show -g "$RG" -n "$APP" -o json | jq -e --arg id "$REGISTRY_ID" '
  ((.identity.userAssignedIdentities // {}) | has($id) | not) and
  all(.properties.configuration.registries[]?; .server != "acrautocheckitvprod.azurecr.io")'
curl -fsS "$API_URL/health/ready" | jq -e '.status=="Ready"'
```

## 4. Variables de producción y corte

En la misma sesión, configurar GitHub. El último comando solicita la conexión Npgsql por entrada oculta. Usar el login migrador de AutoCheckBD, separado del runtime, con conexión directa o Session Pooler en 5432. Ejemplo de estructura para pooler:

```text
Host=<host-session>;Port=5432;Database=postgres;Username=<login-migrador>.<project-ref>;Password=<secreto>;SSL Mode=VerifyFull;Root Certificate=/app/certs/supabase-prod-ca-2021.crt;Minimum Pool Size=0;Maximum Pool Size=2;Timeout=15;Command Timeout=120
```

```bash
AZURE_CLIENT_ID="$CLIENT"
AZURE_TENANT_ID="$TENANT"
AZURE_SUBSCRIPTION_ID="$SUB"
AZURE_RESOURCE_GROUP="$RG"
AZURE_CONTAINER_APP="$APP"
for key in AZURE_CLIENT_ID AZURE_TENANT_ID AZURE_SUBSCRIPTION_ID AZURE_RESOURCE_GROUP AZURE_CONTAINER_APP API_URL; do
  gh variable set "$key" -R "$REPO" --env production --body "${!key}"
done
gh secret set POSTGRES_MIGRATIONS -R "$REPO" --env production
gh workflow run deploy-production.yml -R "$REPO" --ref main
```

Esperar el workflow verde. En Vercel Production ajustar `AUTOCHECK_API_URL` al valor real de `API_URL`, `NEXT_PUBLIC_SUPABASE_REALTIME_PRIVATE=true` y redesplegar. Conservar la integración Git con main. Comprobar `/api/health/backend`, autenticación por rol, Realtime privado, outbox, correo, Atlas, Gemini, PDF y QR (PA-01 a PA-13). Conservar B1 durante la comprobación. No declarar el corte hasta validar el origen efectivo.

## Operación y recuperación

Cada ejecución usa `r<run_id>-<run_attempt>` para solicitar el despliegue. El sufijo solicitado puede diferir del nombre efectivo. Se obtiene `properties.latestRevisionName` de la aplicación con el digest solicitado, se consulta esa revisión por nombre y se verifica actividad, estado Running, salud Healthy e imagen exacta del contenedor api. Ambos endpoints deben responder HTTP 200 con el estado esperado. Azure puede devolver `latestReadyRevisionName=null` incluso con la revisión activa y saludable.

[Deploy Production](../.github/workflows/deploy-production.yml) usa el SHA del push verde de Backend CI. La ejecución manual sin input también exige CI verde de main. Solo se aplica SQL aditivo revisado, con respaldo verificado si hay cambios. Bloquear cambios destructivos en revisión. La etiqueta main identifica la publicación más reciente, no necesariamente la revisión que atiende tráfico. Integrar primero la API y esperar su despliegue antes de integrar consumidores nuevos en Vercel.

Para volver a una imagen GHCR ya publicada, usar el digest anterior del resumen. Verificar compatibilidad con el esquema actual. Se omiten build y migraciones, se mantiene la configuración de workers y se comprueba la revisión y ambos endpoints. No se revierte SQL. Si falla la actualización, el workflow se detiene sin recuperar automáticamente: comprobar en ACA la revisión, el digest y la salud actuales, y coordinar con los demás operadores antes de ejecutar una recuperación manual si corresponde. La comprobación de la imagen por sí sola no evita sobrescribir un cambio concurrente. Ante cancelación, timeout o pérdida de acceso aplicar el mismo procedimiento.

```bash
read -rp 'Digest anterior (sha256:…): ' PREVIOUS
[[ "$PREVIOUS" =~ ^sha256:[a-f0-9]{64}$ ]]
gh workflow run deploy-production.yml -R "$REPO" --ref main -f rollback_image_digest="$PREVIOUS"
```

Referencias de Azure sobre [revisiones](https://learn.microsoft.com/azure/container-apps/revisions), [registro](https://learn.microsoft.com/cli/azure/containerapp/registry) e [identidades](https://learn.microsoft.com/cli/azure/containerapp/identity).
