# NEXORA Identity service. Build context: the Api/ folder.
#   docker build -f src/Services/Identity/Nexora.Identity.Api/Dockerfile -t nexora/identity-api:dev .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
# Pre-generate Wolverine handler code (Messaging:CodeGeneration=Static in production). The host is only built,
# never started, but the token issuer and validators check their settings while the host is built, so a throw-away
# key pair is generated inside this build stage. It is not copied to the final image and signs nothing.
RUN openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out /tmp/codegen.key \
 && openssl pkey -in /tmp/codegen.key -pubout -out /tmp/codegen.pub \
 && ConnectionStrings__Database="Host=codegen;Database=codegen" \
    ConnectionStrings__RabbitMq="amqp://codegen" \
    Authentication__Issuer=codegen Jwt__Issuer=codegen \
    Authentication__SigningKeys__0__KeyId=codegen Authentication__SigningKeys__0__PublicKeyPath=/tmp/codegen.pub \
    Jwt__ActiveKeyId=codegen Jwt__SigningKeys__codegen__PrivateKeyPath=/tmp/codegen.key \
    ASPNETCORE_ENVIRONMENT=Production \
    dotnet run --project src/Services/Identity/Nexora.Identity.Api/Nexora.Identity.Api.csproj -c Release -- codegen write \
 && rm -f /tmp/codegen.key /tmp/codegen.pub
RUN dotnet publish src/Services/Identity/Nexora.Identity.Api/Nexora.Identity.Api.csproj \
    -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
# Non-root user from the base image; the image also runs under an arbitrary UID (OpenShift).
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Nexora.Identity.Api.dll"]