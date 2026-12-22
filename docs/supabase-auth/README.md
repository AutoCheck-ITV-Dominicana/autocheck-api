# Configuración de Supabase Auth

- Authentication → Email Templates → Confirm signup: asunto «Confirma tu correo de AutoCheck», contenido de confirmacion.html.
- Reset password: asunto «Restablece tu contraseña de AutoCheck», contenido de recuperacion.html.
- Mantener la confirmación de correo y SMTP personalizado habilitados. Desactivar el rastreo de clics.
- Authentication → URL Configuration: Site URL = origen HTTPS público del frontend, sin barra final. Autorizar únicamente los orígenes y rutas de retorno aprobados. Para desarrollo local, usar un proyecto aislado y http://localhost:3000.
- Confirmación: ConfirmationURL verifica en Supabase y vuelve al Site URL. El usuario debe iniciar sesión por /login a través de la API para crear su sesión de aplicación. No utilizar los tokens del fragmento como sesión AutoCheck.
- Recuperación: el enlace abre /restablecimiento?token=<TokenHash>. El formulario envía POST /api/auth/restablecimiento con token y nuevaContrasena. Solo la API verifica el hash de un solo uso. Evitar que analítica o registros reciban el hash.
- Verificar ambos correos y enlaces después de publicar las plantillas. Comprobar correo sin confirmar (403 CORREO_NO_VERIFICADO), confirmación seguida de login, recuperación y rechazo del enlace reutilizado.

Referencias: [plantillas de correo](https://supabase.com/docs/guides/auth/auth-email-templates) y [URLs de retorno](https://supabase.com/docs/guides/auth/redirect-urls).

- En Email provider, habilitar Require current password when changing password. La API exige la contraseña actual y verifica un login de prueba antes del cambio; envía también current_password. Supabase exime el token de recuperación de ese requisito. Verificar que restablecimiento por correo sigue funcionando.

## Evidencia de configuración (21/12/2026)

En AutoCheckBD, Supabase confirmó el guardado de las plantillas de confirmación y recuperación, Site URL https://autocheck-fe-chi.vercel.app y los redirects exactos /login y /restablecimiento. Se verificaron Confirm email y SMTP personalizado habilitados, y se activó Require current password when updating. Queda validar entrega real y uso único de enlaces en una cuenta de prueba autorizada, y verificar click tracking en SendGrid.
