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
WORKDIR /app
USER root
RUN apt-get update \
    && apt-get install --yes --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build /out .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "FinanceApp.Api.dll"]
