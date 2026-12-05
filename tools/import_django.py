"""
import_django.py - copy the catalog from the old Django site into the new backend.

What it copies: categories, tags, special menus, discounts, products (with their
category / tag / special-menu / discount links) and product images.
What it does NOT copy: users, carts, orders (those come with auth later).

How it works: it reads the Django SQLite database READ-ONLY and sends everything
through the new admin API (/api/admin/...), so the same validation and image checks
as the admin portal apply. Products are added oldest first, so "newest" sorting
on the shop stays the same.

Safety: it refuses to run if the new catalog already has data, so running it twice
can't create duplicates.

Usage (backend must be running):
    python tools/import_django.py <path to sweet_and_sauna folder> [--api https://localhost:5001]

Example:
    python tools/import_django.py ../sweet_and_sauna
"""
import argparse
import io
import json
import mimetypes
import os
import sqlite3
import ssl
import sys
import uuid
import urllib.error
import urllib.request

P = "sweet_and_sauna_app_"  # Django table prefix


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("django_dir", help="the sweet_and_sauna folder (contains db.sqlite3 and media/)")
    parser.add_argument("--api", default="https://localhost:5001", help="backend URL (default: %(default)s)")
    args = parser.parse_args()

    db_path = os.path.join(args.django_dir, "db.sqlite3")
    media_dir = os.path.join(args.django_dir, "media")
    if not os.path.isfile(db_path):
        sys.exit("Can't find %s" % db_path)

    api = Api(args.api)
    out = io.open(sys.stdout.fileno(), "w", encoding="utf-8", closefd=False)  # Arabic-safe output on Windows

    def log(text):
        out.write(text + "\n")
        out.flush()

    # 1) Safety check: only import into an empty catalog.
    for table in ("products", "categories", "tags", "special-menus", "discounts"):
        if api.get("/api/admin/" + table):
            sys.exit("The new catalog already has %s. Import only works on an empty catalog." % table)

    db = sqlite3.connect("file:%s?mode=ro" % db_path.replace("\\", "/"), uri=True)
    rows = lambda sql: db.execute(sql).fetchall()

    # 2) Lookup tables. Each map is: old Django id -> new id.
    category_ids, tag_ids, menu_ids, discount_ids = {}, {}, {}, {}

    for old_id, name, arabic, description in rows("select id, name, arabic_name, description from %scategory order by id" % P):
        new = api.post("/api/admin/categories", {"name": name, "arabicName": arabic, "description": description})
        category_ids[old_id] = new["id"]
    log("Categories:    %d" % len(category_ids))

    for old_id, name, arabic in rows("select id, name, arabic_name from %stags order by id" % P):
        tag_ids[old_id] = api.post("/api/admin/tags", {"name": name, "arabicName": arabic})["id"]
    log("Tags:          %d" % len(tag_ids))

    for old_id, name, arabic, priority in rows("select id, name, arabic_name, priority from %sspecial_menu order by id" % P):
        new = api.post("/api/admin/special-menus", {"name": name, "arabicName": arabic, "priority": priority, "productIds": []})
        menu_ids[old_id] = new["id"]
    log("Special menus: %d" % len(menu_ids))

    for old_id, name, arabic, percentage in rows("select id, name, arabic_name, percentage from %sdiscount order by id" % P):
        new = api.post("/api/admin/discounts", {"name": name, "arabicName": arabic, "percentage": float(percentage), "productIds": []})
        discount_ids[old_id] = new["id"]
    log("Discounts:     %d" % len(discount_ids))

    # 3) Product links (Django join tables). Sets also drop Django's duplicate rows.
    def links(table, column, id_map):
        result = {}
        for product_id, other_id in rows("select product_id, %s from %s%s" % (column, P, table)):
            result.setdefault(product_id, set()).add(id_map[other_id])
        return result

    product_categories = links("product_category", "category_id", category_ids)
    product_tags = links("product_tag", "tag_id", tag_ids)
    product_menus = links("product_special_menu", "special_field_id", menu_ids)
    product_discounts = links("product_discount", "discount_id", discount_ids)

    # 4) Products, oldest first, then their image.
    products = rows(
        "select id, name, arabic_name, price, quantity, description, image from %sproduct order by created_at, id" % P)
    images_done, problems = 0, []
    for old_id, name, arabic, price, quantity, description, image in products:
        new = api.post("/api/admin/products", {
            "name": name,
            "arabicName": arabic,
            "price": float(price),
            "quantity": quantity,
            "description": description,
            "categoryIds": sorted(product_categories.get(old_id, [])),
            "tagIds": sorted(product_tags.get(old_id, [])),
            "specialMenuIds": sorted(product_menus.get(old_id, [])),
            "discountIds": sorted(product_discounts.get(old_id, [])),
        })
        if image:
            path = os.path.join(media_dir, image)
            if os.path.isfile(path):
                try:
                    api.upload("/api/admin/products/%d/image" % new["id"], path)
                    images_done += 1
                except ApiError as error:
                    problems.append("product %d (%s): image not uploaded: %s" % (old_id, name, error))
            else:
                problems.append("product %d (%s): image file missing: %s" % (old_id, name, image))
        log("  product %2d -> %2d  %s" % (old_id, new["id"], name))

    log("Products:      %d (images: %d)" % (len(products), images_done))
    for problem in problems:
        log("PROBLEM: " + problem)
    log("Done.")


class ApiError(Exception):
    pass


class Api:
    """Tiny JSON client for the backend (standard library only)."""

    def __init__(self, base):
        self.base = base.rstrip("/")
        # The local dev certificate isn't trusted by Python; only skip the check for localhost.
        self.ssl = ssl._create_unverified_context() if "localhost" in self.base else None

    def get(self, path):
        return self._send("GET", path)

    def post(self, path, body):
        return self._send("POST", path, json.dumps(body).encode("utf-8"), "application/json; charset=utf-8")

    def upload(self, path, file_path):
        boundary = uuid.uuid4().hex
        with open(file_path, "rb") as f:
            content = f.read()
        mime = mimetypes.guess_type(file_path)[0] or "application/octet-stream"
        body = (
            ("--%s\r\nContent-Disposition: form-data; name=\"file\"; filename=\"%s\"\r\nContent-Type: %s\r\n\r\n"
             % (boundary, os.path.basename(file_path), mime)).encode("utf-8")
            + content + ("\r\n--%s--\r\n" % boundary).encode("utf-8"))
        return self._send("POST", path, body, "multipart/form-data; boundary=" + boundary)

    def _send(self, method, path, data=None, content_type=None):
        request = urllib.request.Request(self.base + path, data=data, method=method)
        if content_type:
            request.add_header("Content-Type", content_type)
        try:
            with urllib.request.urlopen(request, context=self.ssl) as response:
                text = response.read().decode("utf-8")
                return json.loads(text) if text else None
        except urllib.error.HTTPError as error:
            raise ApiError("%s %s -> %d %s" % (method, path, error.code, error.read().decode("utf-8", "replace")))
        except urllib.error.URLError as error:
            sys.exit("Can't reach the backend at %s (%s). Is it running?" % (self.base, error.reason))


if __name__ == "__main__":
    main()
