ARG SDK_IMAGE
ARG RUNTIME_IMAGE
FROM ${SDK_IMAGE} AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/FinanceApp.Worker/FinanceApp.Worker.csproj \
    && dotnet publish src/FinanceApp.Worker/FinanceApp.Worker.csproj \
       --configuration Release --no-restore --output /out /p:UseAppHost=false

FROM ${RUNTIME_IMAGE} AS runtime
USER root
RUN tdnf install -y git openssh-clients \
    && tdnf clean all
WORKDIR /app
COPY --from=build /out .
USER $APP_UID
ENTRYPOINT ["dotnet", "FinanceApp.Worker.dll"]
