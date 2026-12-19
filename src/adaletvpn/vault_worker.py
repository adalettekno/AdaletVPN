import ctypes as C
import json
import re
import sys

from adaletvpn.errors import disable_core_dumps


class GList(C.Structure):
    pass
GList._fields_ = [('data', C.c_void_p), ('next', C.POINTER(GList)), ('prev', C.POINTER(GList))]


class GError(C.Structure):
    _fields_ = [('domain', C.c_uint32), ('code', C.c_int), ('message', C.c_char_p)]


class StoreError(Exception):
    pass


def ready_collection():
    # Read-only calls: never ask Secret Service to create or unlock a collection.
    from gi.repository import Gio, GLib
    try:
        bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
        def call(destination, path, interface, method, args, result):
            return bus.call_sync(destination, path, interface, method, args,
                                 GLib.VariantType.new(result),
                                 Gio.DBusCallFlags.NO_AUTO_START, 3000, None).unpack()
        owner, = call('org.freedesktop.DBus', '/org/freedesktop/DBus',
                      'org.freedesktop.DBus', 'GetNameOwner',
                      GLib.Variant('(s)', ('org.freedesktop.secrets',)), '(s)')
        path, = call(owner, '/org/freedesktop/secrets',
                     'org.freedesktop.Secret.Service', 'ReadAlias',
                     GLib.Variant('(s)', ('default',)), '(o)')
        if path in ('/', '/org/freedesktop/secrets/collection/session'):
            raise StoreError('no_collection')
        locked, = call(owner, path, 'org.freedesktop.DBus.Properties', 'Get',
                       GLib.Variant('(ss)', ('org.freedesktop.Secret.Collection', 'Locked')), '(v)')
        if locked:
            raise StoreError('locked')
        return path
    except GLib.Error:
        raise StoreError('unavailable') from None


class SecretStore:
    def __init__(self):
        self.secret = C.CDLL('libsecret-1.so.0')
        self.glib = C.CDLL('libglib-2.0.so.0')
        self.gobject = C.CDLL('libgobject-2.0.so.0')
        self.gio = C.CDLL('libgio-2.0.so.0')
        P = C.c_void_p
        E = C.POINTER(P)
        def fn(lib, name, result, args):
            f = getattr(lib, name); f.restype = result; f.argtypes = args; return f
        self.table = fn(self.glib,'g_hash_table_new',P,[P,P])
        self.insert = fn(self.glib,'g_hash_table_insert',C.c_int,[P,C.c_char_p,C.c_char_p])
        self.unref = fn(self.glib,'g_hash_table_unref',None,[P])
        self.io_error_quark = fn(self.gio,'g_io_error_quark',C.c_uint32,[])
        self.secret_error_quark = fn(self.secret,'secret_error_get_quark',C.c_uint32,[])
        self.error_free = fn(self.glib,'g_error_free',None,[P])
        self.list_free = fn(self.glib,'g_list_free',None,[C.POINTER(GList)])
        self.object_unref = fn(self.gobject,'g_object_unref',None,[P])
        self.store = fn(self.secret,'secret_password_storev_sync',C.c_int,[P,P,C.c_char_p,C.c_char_p,C.c_char_p,P,E])
        self.load_secret = fn(self.secret,'secret_item_load_secret_sync',C.c_int,[P,P,E])
        self.get_secret = fn(self.secret,'secret_item_get_secret',P,[P])
        self.get_text = fn(self.secret,'secret_value_get_text',C.c_char_p,[P])
        self.value_unref = fn(self.secret,'secret_value_unref',None,[P])
        self.password_free = fn(self.secret,'secret_password_free',None,[P])
        self.search = fn(self.secret,'secret_service_search_sync',C.POINTER(GList),[P,P,P,C.c_int,P,E])
        self.locked = fn(self.secret,'secret_item_get_locked',C.c_int,[P])
        self.remote_error = fn(self.gio,'g_dbus_error_get_remote_error',P,[P])
        self.free = fn(self.glib,'g_free',None,[P])
        self.remove = fn(self.secret,'secret_item_delete_sync',C.c_int,[P,P,E])

    def checked(self, function, *args):
        error = C.c_void_p()
        value = function(*args, C.byref(error))
        if error:
            remote = self.remote_error(error)
            name = C.string_at(remote).decode() if remote else ''
            if remote: self.free(remote)
            details = C.cast(error, C.POINTER(GError)).contents
            domain, number = details.domain, details.code
            self.error_free(error)
            code = ('cancelled' if domain == self.io_error_quark() and number == 19 else
                    'locked' if name == 'org.freedesktop.Secret.Error.IsLocked' or
                    (domain == self.secret_error_quark() and number == 2) else
                    'unavailable' if name in ('org.freedesktop.DBus.Error.ServiceUnknown',
                    'org.freedesktop.DBus.Error.NameHasNoOwner', 'org.freedesktop.DBus.Error.Spawn.ServiceNotFound',
                    'org.freedesktop.DBus.Error.Disconnected') else 'failed')
            raise StoreError(code)
        return value

    def delete_all_matches(self, attributes):

        items = self.checked(self.search, None, None, attributes, 1, None)
        node = items
        try:
            while node:
                if self.locked(node.contents.data):
                    raise StoreError('locked')
                node = node.contents.next
            node = items
            while node:
                if not self.checked(self.remove, node.contents.data, None):
                    raise RuntimeError('delete')
                node = node.contents.next
        finally:
            node = items
            while node:
                self.object_unref(node.contents.data); node = node.contents.next
            self.list_free(items)
        remaining = self.checked(self.search, None, None, attributes, 1, None)
        if remaining:
            node = remaining
            while node:
                self.object_unref(node.contents.data); node = node.contents.next
            self.list_free(remaining)
            raise RuntimeError('remaining')
        return True

    def release_items(self, items):
        node = items
        while node:
            self.object_unref(node.contents.data)
            node = node.contents.next
        self.list_free(items)

    def check_matches_unlocked(self, table):
        items = self.checked(self.search, None, None, table, 1, None)
        try:
            node = items
            while node:
                if self.locked(node.contents.data):
                    raise StoreError('locked')
                node = node.contents.next
        finally:
            self.release_items(items)

    def execute(self, request):
        operation = request.get('operation')
        key = request.get('key')
        expected = {'operation'} | ({'key'} if key is not None else set()) | ({'record'} if operation == 'save' else set())
        if set(request) != expected or operation not in ('save','load','delete'):
            raise ValueError('request')
        if key is not None and (not isinstance(key,str) or not re.fullmatch('[0-9a-f]{64}',key)):
            raise ValueError('key')
        if operation != 'delete' and key is None:
            raise ValueError('key')
        collection = ready_collection()
        attrs = {b'xdg:schema': b'com.adalettekno.AdaletVPN.Credentials.v1', b'application': b'com.adalettekno.AdaletVPN'}
        if key is not None: attrs[b'certificate'] = key.encode()
        table = self.table(C.cast(self.glib.g_str_hash,C.c_void_p),C.cast(self.glib.g_str_equal,C.c_void_p))
        try:
            for name, value in attrs.items(): self.insert(table,name,value)
            if operation == 'delete': return self.delete_all_matches(table)
            if operation == 'save':
                from adaletvpn.vault import decode_record
                credentials = decode_record(request['record']); credentials.clear()
                encoded = json.dumps(request['record']).encode()
                self.check_matches_unlocked(table)
                if not self.checked(self.store,None,table,collection.encode(),'AdaletVPN bağlantı bilgileri'.encode(),encoded,None):
                    raise StoreError('failed')
                return True
            items = self.checked(self.search,None,None,table,1,None)
            try:
                if not items:
                    return None
                node = items
                while node:
                    if self.locked(node.contents.data):
                        raise StoreError('locked')
                    node = node.contents.next
                item = items.contents.data
                if not self.checked(self.load_secret, item, None):
                    raise StoreError('failed')
                value = self.get_secret(item)
                if not value:
                    raise StoreError('failed')
                try:
                    return json.loads(self.get_text(value).decode())
                finally:
                    self.value_unref(value)
            finally:
                self.release_items(items)
        finally:
            self.unref(table)


def main():
    disable_core_dumps()
    try:
        raw = sys.stdin.buffer.read(16385)
        if len(raw) > 16384: raise ValueError('size')
        request = json.loads(raw)
        result = SecretStore().execute(request)
        print(json.dumps({'result': result}))
    except StoreError as error:
        print(json.dumps({'error': str(error)}))
        return 1
    except OSError:
        print(json.dumps({'error': 'unavailable'}))
        return 1
    except Exception:
        print(json.dumps({'error': 'failed'}))
        return 1
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
