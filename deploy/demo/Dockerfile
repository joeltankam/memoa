FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY . .
USER $APP_UID
ENTRYPOINT ["dotnet", "Cassy.Sample.Local.dll"]
