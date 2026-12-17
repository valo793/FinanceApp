# Login, MFA e sessões (FI06)

Esta versão da API traz uma migração pequena, só na tabela `users`. Ela acrescenta três colunas, `MfaPendingSecret`, `MfaChallengeId` e `MfaChallengeFailures`, e corrige o texto de `PasswordHashVersion` de `argon2id` para `pbkdf2-v3`, que é o algoritmo realmente usado. Nenhum dado é apagado.

## Como aplicar

Siga o mesmo caminho de `deploy/analytics/DEPLOY.md`: backup (passo 3), depois o serviço `migrate` (passo 5), depois suba a API. O `migrate` aplica todas as migrações que faltam, esta incluída. Se o servidor ainda não recebeu a versão das análises, ela entra junto, na ordem certa.

Para aplicar à mão, use `migration.sql` desta pasta. Ele pode rodar mais de uma vez, e não faz nada se a migração já foi aplicada. Ele exige que `20261211223516_AddAnalyticsFoundation` já esteja no banco.

```bash
sql < migration.sql
```

Para desfazer, volte a imagem anterior da API e rode `rollback.sql`. Ele remove as três colunas. Quem estava no meio de uma ativação de MFA precisa começar de novo.

## O que muda para quem usa

- Os segredos de MFA passam a ser gravados cifrados. Um segredo que já está no banco em texto puro é cifrado no próximo login com MFA dessa pessoa.
- Os códigos de recuperação novos têm o formato `XXXXX-XXXXX` e são guardados com sal, como as senhas. Os códigos de 8 dígitos gerados antes continuam valendo, uma vez cada.
- "Sair" encerra só a sessão do aparelho. A rota nova `POST /api/v1/auth/logout/all` encerra todas.
- Um refresh token usado duas vezes encerra todas as sessões daquele login, porque é sinal de que o token foi copiado.
- Depois de 5 senhas erradas seguidas, a conta espera 1 minuto, depois 2, 4, 8 e no máximo 15 minutos a cada nova senha errada.
- Cada login com MFA aceita no máximo 5 códigos errados. Depois disso, é preciso digitar a senha de novo.

## Configurações novas (todas opcionais)

| Variável | Padrão | Para que serve |
|---|---|---|
| `Auth__AllowRegistration` | `true` | `false` faz a API recusar contas novas com 403. As contas que já existem continuam funcionando. |
| `RateLimits__AuthPerMinute` | `10` | Pedidos por minuto, por endereço, às rotas `auth/*`. O excesso recebe 429. |
| `RateLimits__ExternalPerMinute` | `30` | Pedidos por minuto, por pessoa, a `investments/validate` e `investments/sync`. |
| `Security__MfaEncryptionKey` | a chave do JWT | Chave própria, de pelo menos 32 caracteres, para cifrar os segredos de MFA. |

**Cuidado com a chave do JWT.** Sem `Security__MfaEncryptionKey`, os segredos de MFA são cifrados com uma chave derivada de `Jwt__SigningKey`. Se você trocar a chave do JWT, quem tem MFA só consegue entrar com um código de recuperação. Para trocar a chave do JWT com segurança, primeiro defina `Security__MfaEncryptionKey` e faça cada pessoa com MFA entrar uma vez. Depois disso, a troca não afeta mais o MFA.

O limite por endereço vê o endereço que chega à API. Se houver um proxy na frente, todas as pessoas parecem vir do mesmo endereço e dividem o limite. Se isso incomodar, aumente `RateLimits__AuthPerMinute`.
