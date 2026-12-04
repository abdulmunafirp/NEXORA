# NEXORA Sample service. Build context: the Api/ folder.
#   docker build -f src/Services/Sample/Nexora.Sample.Api/Dockerfile -t nexora/sample-api:dev .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
# Pre-generate Wolverine handler code (Messaging:CodeGeneration=Static in production). The host is only built,
# never started, so the connection strings are inert placeholders. Token validation checks its settings while the
# host is built, so a throw-away public key is generated inside this build stage (not copied to the final image).
RUN openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 2>/dev/null | openssl pkey -pubout -out /tmp/codegen.pub \
 && ConnectionStrings__Database="Host=codegen;Database=codegen" \
    ConnectionStrings__RabbitMq="amqp://codegen" \
    Authentication__Issuer=codegen Authentication__SigningKeys__0__KeyId=codegen Authentication__SigningKeys__0__PublicKeyPath=/tmp/codegen.pub \
    ConnectionStrings__Redis="codegen:6379" \
    ASPNETCORE_ENVIRONMENT=Production \
    dotnet run --project src/Services/Sample/Nexora.Sample.Api/Nexora.Sample.Api.csproj -c Release -- codegen write
RUN dotnet publish src/Services/Sample/Nexora.Sample.Api/Nexora.Sample.Api.csproj \
    -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
# Non-root user from the base image; the image also runs under an arbitrary UID (OpenShift).
USER $APP_UID
EXPOSE 8080 8081
ENTRYPOINT ["dotnet", "Nexora.Sample.Api.dll"]
