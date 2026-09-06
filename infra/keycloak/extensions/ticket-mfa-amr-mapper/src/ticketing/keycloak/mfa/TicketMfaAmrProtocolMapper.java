package ticketing.keycloak.mfa;

import org.keycloak.models.AuthenticationExecutionModel;
import org.keycloak.models.AuthenticationFlowModel;
import org.keycloak.models.ClientSessionContext;
import org.keycloak.models.KeycloakSession;
import org.keycloak.models.ProtocolMapperModel;
import org.keycloak.models.RealmModel;
import org.keycloak.models.UserSessionModel;
import org.keycloak.protocol.ProtocolMapper;
import org.keycloak.protocol.oidc.mappers.AbstractOIDCProtocolMapper;
import org.keycloak.protocol.oidc.mappers.OIDCAccessTokenMapper;
import org.keycloak.protocol.oidc.mappers.OIDCIDTokenMapper;
import org.keycloak.provider.ProviderConfigProperty;
import org.keycloak.representations.IDToken;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Emits the OIDC `amr` claim from the executions Keycloak records on the user
 * session note `authenticators-completed` (a JSON map executionId -> epoch).
 * Keycloak 26's built-in AmrProtocolMapper expects a different (older) note
 * format and therefore always returns an empty list for conditional-OTP
 * logins; this mapper resolves each execution id back to its provider through
 * the realm flow tree and maps MFA-relevant providers to amr values.
 *
 * Sessions that never executed an OTP/WebAuthn step produce no `amr` claim.
 */
public class TicketMfaAmrProtocolMapper extends AbstractOIDCProtocolMapper
        implements OIDCAccessTokenMapper, OIDCIDTokenMapper, ProtocolMapper {

    public static final String PROVIDER_ID = "ticket-mfa-amr-mapper";
    public static final String EXECUTIONS_NOTE = "authenticators-completed";
    public static final String PWD_PROVIDER = "auth-username-password-form";

    private static final Map<String, String> PROVIDER_TO_AMR = new HashMap<>();

    static {
        PROVIDER_TO_AMR.put(PWD_PROVIDER, "pwd");
        PROVIDER_TO_AMR.put("auth-otp-form", "otp");
        PROVIDER_TO_AMR.put("auth-webauthn-authenticator", "webauthn");
        PROVIDER_TO_AMR.put("auth-webauthn-form", "webauthn");
    }

    @Override
    public String getId() {
        return PROVIDER_ID;
    }

    @Override
    public String getDisplayType() {
        return "Ticket: AMR from completed executions";
    }

    @Override
    public String getDisplayCategory() {
        return "Token mapper";
    }

    @Override
    public String getHelpText() {
        return "Emits the amr claim based on Keycloak's 'authenticators-completed' user session "
                + "note (executionId -> epoch). The built-in AMR mapper is broken for conditional "
                + "OTP logins on Keycloak 26 because the stored note format changed; this mapper "
                + "resolves execution ids through the realm authentication flow tree.";
    }

    @Override
    public String getProtocol() {
        return "openid-connect";
    }

    @Override
    public List<ProviderConfigProperty> getConfigProperties() {
        return new ArrayList<>();
    }

    @Override
    protected void setClaim(IDToken token, ProtocolMapperModel mappingModel,
                            UserSessionModel userSession, KeycloakSession keycloakSession,
                            ClientSessionContext clientSessionCtx) {
        String raw = userSession.getNote(EXECUTIONS_NOTE);
        if (raw == null || raw.isBlank()) {
            return;
        }
        Set<String> executedIds = parseExecutionIds(raw);
        if (executedIds.isEmpty()) {
            return;
        }
        RealmModel realm = userSession.getRealm();
        Map<String, String> idToProvider = collectExecutionProviders(realm);

        Set<String> amr = new LinkedHashSet<>();
        for (String id : executedIds) {
            String provider = idToProvider.get(id);
            String method = provider == null ? null : PROVIDER_TO_AMR.get(provider);
            if (method != null) {
                amr.add(method);
            }
        }
        if (!amr.isEmpty()) {
            token.setOtherClaims("amr", new ArrayList<>(amr));
        }
    }

    private static Set<String> parseExecutionIds(String rawJson) {
        Set<String> ids = new LinkedHashSet<>();
        // {"<uuid>":<epoch>,"<uuid>":<epoch>}
        Matcher m = Pattern.compile("\"([0-9a-fA-F-]{36})\"\\s*:").matcher(rawJson);
        while (m.find()) {
            ids.add(m.group(1));
        }
        return ids;
    }

    private static Map<String, String> collectExecutionProviders(RealmModel realm) {
        Map<String, String> idToProvider = new HashMap<>();
        List<String> pending = new ArrayList<>();
        for (AuthenticationFlowModel top : realm.getAuthenticationFlowsStream().toList()) {
            pending.add(top.getId());
        }
        Set<String> visited = new java.util.HashSet<>();
        while (!pending.isEmpty()) {
            String flowId = pending.remove(pending.size() - 1);
            if (!visited.add(flowId)) {
                continue;
            }
            for (AuthenticationExecutionModel ex : realm.getAuthenticationExecutionsStream(flowId).toList()) {
                String provider = ex.getAuthenticator();
                if (provider != null && !provider.isBlank()) {
                    idToProvider.put(ex.getId(), provider);
                }
                String childFlowId = ex.getFlowId();
                if (childFlowId != null && !childFlowId.isBlank()) {
                    pending.add(childFlowId);
                }
            }
        }
        return idToProvider;
    }
}
