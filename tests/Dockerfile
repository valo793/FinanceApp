ARG SDK_IMAGE
FROM ${SDK_IMAGE}
WORKDIR /src
COPY . .
RUN dotnet test tests/FinanceApp.UnitTests/FinanceApp.UnitTests.csproj \
    --configuration Release \
    --nologo
