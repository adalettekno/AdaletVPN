import asyncio
import socket
import unittest
from types import SimpleNamespace
from unittest.mock import AsyncMock, Mock, patch

from adaletvpn.connection_view import ConnectionView
from adaletvpn.core import ConnectionError, Controller, Credentials, State
from adaletvpn.errors import CodedError, MESSAGES
from adaletvpn.networkmanager import NetworkManagerVPN
from adaletvpn.preflight import VPNProfile, check_gateway_access
from test_networkmanager import certificate


UNREACHABLE = (
    "UYAP VPN sunucusuna erişilemiyor. İnternet bağlantınızı kontrol ediniz. "
    "UYAP sistemlerinde geçici kesinti veya bakım çalışması olabilir."
)


class ServerAccessTests(unittest.IsolatedAsyncioTestCase):
    async def test_plain_tcp_probe_closes_socket_and_uses_five_second_deadline(self):
        writer = Mock()
        with patch("asyncio.open_connection", new_callable=AsyncMock, return_value=(None, writer)) as open_tcp, patch(
            "asyncio.wait_for", wraps=asyncio.wait_for
        ) as deadline:
            await check_gateway_access(VPNProfile())
        open_tcp.assert_awaited_once_with("vpn.uyap.gov.tr", 443, happy_eyeballs_delay=0.25)
        self.assertEqual(deadline.call_args.args[1], 5)
        writer.close.assert_called_once_with()
        writer.write.assert_not_called()

    async def test_dns_and_tcp_errors_have_the_same_safe_message(self):
        for error in (socket.gaierror("private DNS detail"), ConnectionRefusedError(), OSError()):
            with self.subTest(error=error), patch("asyncio.open_connection", side_effect=error):
                with self.assertRaises(CodedError) as caught:
                    await check_gateway_access(VPNProfile())
                self.assertEqual(caught.exception.code, "server_unreachable")
                self.assertEqual(str(caught.exception), UNREACHABLE)

    async def test_timeout_cancels_pending_connection(self):
        cancelled = asyncio.Event()

        async def unreachable(*args, **kwargs):
            try:
                await asyncio.Future()
            finally:
                cancelled.set()

        with patch("asyncio.open_connection", side_effect=unreachable):
            with self.assertRaises(CodedError) as caught:
                await check_gateway_access(VPNProfile(), timeout=0.02)
        self.assertEqual(str(caught.exception), UNREACHABLE)
        self.assertTrue(cancelled.is_set())

    async def test_invalid_profile_never_opens_a_socket(self):
        with patch("asyncio.open_connection", new_callable=AsyncMock) as open_tcp:
            with self.assertRaises(ConnectionError):
                await check_gateway_access(VPNProfile(gateway="https://other.example"))
        open_tcp.assert_not_awaited()


class ConnectionPreflightTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        self.provider = SimpleNamespace(list_certificates=AsyncMock(return_value=(certificate(),)))
        self.client = NetworkManagerVPN()
        self.client.authenticate = AsyncMock()
        self.client.connect = AsyncMock()
        self.client.disconnect = AsyncMock()
        self.controller = Controller(self.provider, self.client)
        await self.controller.scan()
        self.provider.list_certificates.reset_mock()
        self.credentials = Credentials("ab123", "test-pin", "test-password")

    async def test_unreachable_server_stops_before_card_authentication_and_cleanup(self):
        with patch("asyncio.open_connection", side_effect=ConnectionRefusedError()):
            with self.assertRaises(ConnectionError) as caught:
                await self.controller.connect(self.credentials)
        self.assertEqual(str(caught.exception), UNREACHABLE)
        self.assertEqual(self.controller.error, MESSAGES["server_unreachable"])
        self.assertEqual(self.controller.error_code, "server_unreachable")
        self.assertEqual(self.controller.state, State.ERROR)
        self.assertTrue(self.controller.can_start)
        self.assertFalse(self.controller.needs_cleanup)
        self.provider.list_certificates.assert_not_awaited()
        self.client.authenticate.assert_not_awaited()
        self.client.connect.assert_not_awaited()
        self.client.disconnect.assert_not_awaited()
        self.assertEqual((self.credentials.username, self.credentials.pin, self.credentials.password), ("", "", ""))

    async def test_successful_probe_precedes_scan_and_authentication(self):
        order = []

        async def probe(*args, **kwargs):
            self.assertEqual(self.controller.state, State.CHECKING_SERVER)
            view = ConnectionView.from_controller(self.controller, busy=True)
            self.assertTrue(view.in_progress)
            self.assertTrue(view.can_stop)
            self.assertFalse(view.can_connect)
            order.append("probe")
            return None, Mock()

        async def scan():
            self.assertEqual(self.controller.state, State.SCANNING)
            order.append("scan")
            return self.controller.certificates

        async def authenticate(*args):
            self.assertEqual(self.controller.state, State.AUTHENTICATING)
            order.append("authenticate")

        self.provider.list_certificates.side_effect = scan
        self.client.authenticate.side_effect = authenticate
        with patch("asyncio.open_connection", side_effect=probe):
            await self.controller.connect(self.credentials)
        self.assertEqual(order, ["probe", "scan", "authenticate"])
        self.assertEqual(self.controller.state, State.CONNECTED)

    async def test_cancelling_probe_does_not_start_authentication(self):
        started = asyncio.Event()

        async def probe(*args, **kwargs):
            started.set()
            await asyncio.Future()

        with patch("asyncio.open_connection", side_effect=probe):
            task = asyncio.create_task(self.controller.connect(self.credentials))
            await started.wait()
            task.cancel()
            with self.assertRaises(asyncio.CancelledError):
                await task
        self.assertEqual(self.controller.state, State.DISCONNECTED)
        self.assertTrue(self.controller.can_start)
        self.assertIsNone(self.controller.error)
        self.client.authenticate.assert_not_awaited()
        self.client.disconnect.assert_not_awaited()
        self.assertEqual(self.credentials.pin, "")
