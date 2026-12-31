# Shops

The shop files are `shops.tsv` and `shop_items.tsv` which are the legacy sql tables but as TSV

## Generating tsv

```shell
docker run --rm mysql:latest mysql -h host.docker.internal -P 3306 -u root -pREPLACE_ME -e "SELECT * FROM player.shop;" > shops.tsv
docker run --rm mysql:latest mysql -h host.docker.internal -P 3306 -u root -pREPLACE_ME -e "SELECT * FROM player.shop_item;" > shop_items.tsv
```

A shop is opened by a click on its keeper, the NPC of `npc_vnum`. A shop with `npc_vnum` 0 has no keeper: the server leaves it out. A click on a player opens no NPC shop (on a player who sells, it opens his private shop).
