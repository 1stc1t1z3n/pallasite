# Account creation

With `Pallasite.Single` (the download), run `./Pallasite.Single create-account` in its folder, or `create-account.cmd` /
`create-account.sh`: it asks for the name and the password and writes the account to `data/database.db`. With the
separate `Auth` server, add it to the database as below.

Passwords are stored as BCrypt hashes. Make the hash on your own machine, for example with
`htpasswd -nBC 12 "" | cut -d: -f2`, which asks for the password. Do not type a real password into a website.

## Create a new account

* Replace `SOME_GUID` with any valid guid which is not already used
* Replace `ACCOUNT_NAME` with the login name for the account
* Replace `YOUR_PASSWORD_HASH` with the hash

```sql
INSERT INTO accounts (Id, Username, Password, Email, Status, LastLogin, CreatedAt, UpdatedAt, DeleteCode)
VALUES ('SOME_GUID', 'ACCOUNT_NAME', 'YOUR_PASSWORD_HASH', 'some@mail.com', 1, null, DEFAULT, DEFAULT, '1234567');
```
