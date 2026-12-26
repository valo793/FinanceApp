# Supply immutable image references such as
# mcr.microsoft.com/dotnet/sdk@sha256:<digest> at build time.
ARG SDK_IMAGE
ARG RUNTIME_IMAGE
FROM ${SDK_IMAGE} AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/FinanceApp.Api/FinanceApp.Api.csproj \
    && dotnet publish src/FinanceApp.Api/FinanceApp.Api.csproj \
       --configuration Release --no-restore --output /out /p:UseAppHost=false

FROM ${RUNTIME_IMAGE} AS runtime
# The base image can lag behind Azure Linux security fixes; the release scan fails on any fixable CVE.
USER root
RUN tdnf upgrade -y \
    && tdnf clean all
WORKDIR /app
COPY --from=build /out .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "FinanceApp.Api.dll"]
