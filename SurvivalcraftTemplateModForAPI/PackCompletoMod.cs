using System;
using System.Collections.Generic;
using Engine;
using Engine.Graphics;
using Game;
using GameEntitySystem;
using TemplatesDatabase;

namespace PackCompletoJoaoVitor
{
    // =========================================================================
    // 1. CONFIGURAÇÃO CENTRAL DO MOD (DANOS E PARÂMETROS)
    // =========================================================================
    public static class ModConfig
    {
        public const float DanoPistola = 40f;
        public const float DanoEspingarda12 = 150f;
        public const float DanoMetralhadora = 40f;

        public const float DistanciaAgressaoCacador = 14f;
        public const float DistanciaAgressaoColonizador = 18f;
        public const float VelocidadeMoto = 16f;
    }

    // =========================================================================
    // 2. SISTEMA DE ARMAS (PISTOLA 40, ESPINGARDA 12 150, METRALHADORA 40)
    // =========================================================================
    public abstract class ArmaDeFogoBaseBlock : FlatBlock
    {
        public abstract float DanoBase { get; }
        public abstract float CadenciaSegundos { get; }
        public abstract float VelocidadeProjetil { get; }
        public abstract int ProjeteisPorDisparo { get; }
        public abstract float Dispersao { get; }

        private double m_ultimoTiroTime;

        public override bool OnUse(Vector3 start, Vector3 direction, ComponentMiner componentMiner)
        {
            double agora = Time.FrameStartTime;
            if (agora - m_ultimoTiroTime < CadenciaSegundos)
                return false;

            m_ultimoTiroTime = agora;
            var subsystemProjectiles = componentMiner.Project.FindSubsystem<SubsystemProjectiles>(true);
            var subsystemAudio = componentMiner.Project.FindSubsystem<SubsystemAudio>(true);
            var random = new Game.Random();

            for (int i = 0; i < ProjeteisPorDisparo; i++)
            {
                Vector3 dirComDispersao = direction + new Vector3(
                    random.Float(-Dispersao, Dispersao),
                    random.Float(-Dispersao, Dispersao),
                    random.Float(-Dispersao, Dispersao)
                );
                dirComDispersao = Vector3.Normalize(dirComDispersao);

                // Usa projétil de bala de mosquete (MusketBall) ajustando potência/velocidade
                int bulletValue = Terrain.MakeBlockValue(213); // ID base do projétil de mosquete
                Projectile proj = subsystemProjectiles.FireProjectile(
                    bulletValue,
                    start + dirComDispersao * 0.6f,
                    dirComDispersao * VelocidadeProjetil,
                    Vector3.Zero,
                    componentMiner.ComponentCreature
                );

                if (proj != null)
                {
                    // Escala de dano aplicada no impacto via SubsystemArmasDanos
                    SubsystemArmasDanos.RegistrarDanoProjetil(proj, DanoBase);
                }
            }

            subsystemAudio.PlaySound("Audio/Items/MusketFire", 1f, random.Float(-0.1f, 0.1f), start, 15f, true);
            return true;
        }
    }

    public class PistolaBlock : ArmaDeFogoBaseBlock
    {
        public const int Index = 301;
        public override float DanoBase => ModConfig.DanoPistola; // 40 de dano
        public override float CadenciaSegundos => 0.35f;
        public override float VelocidadeProjetil => 75f;
        public override int ProjeteisPorDisparo => 1;
        public override float Dispersao => 0.015f;
    }

    public class Espingarda12Block : ArmaDeFogoBaseBlock
    {
        public const int Index = 302;
        public override float DanoBase => ModConfig.DanoEspingarda12; // 150 de dano
        public override float CadenciaSegundos => 0.95f;
        public override float VelocidadeProjetil => 65f;
        public override int ProjeteisPorDisparo => 1; // 150 total concentrado (ou divida por chumbos)
        public override float Dispersao => 0.04f;
    }

    public class MetralhadoraBlock : ArmaDeFogoBaseBlock
    {
        public const int Index = 303;
        public override float DanoBase => ModConfig.DanoMetralhadora; // 40 de dano por tiro
        public override float CadenciaSegundos => 0.10f; // Rajada rápida
        public override float VelocidadeProjetil => 85f;
        public override int ProjeteisPorDisparo => 1;
        public override float Dispersao => 0.03f;
    }

    // =========================================================================
    // 3. SUBSISTEMA DE CONTROLE DE DANO EXATO (40 / 150 / 40) E REVIDE
    // =========================================================================
    public class SubsystemArmasDanos : Subsystem, IUpdateable
    {
        private static readonly Dictionary<Projectile, float> m_danosCustomizados = new Dictionary<Projectile, float>();
        public UpdateOrder UpdateOrder => UpdateOrder.Default;

        public static void RegistrarDanoProjetil(Projectile proj, float dano)
        {
            if (proj != null)
                m_danosCustomizados[proj] = dano;
        }

        public void Update(float dt)
        {
            var subsystemBodies = Project.FindSubsystem<SubsystemBodies>(true);
            var paraRemover = new List<Projectile>();

            foreach (var kvp in m_danosCustomizados)
            {
                Projectile proj = kvp.Key;
                float dano = kvp.Value;

                if (proj == null || proj.ToRemove)
                {
                    paraRemover.Add(proj);
                    continue;
                }

                // Verifica colisão próxima com criaturas para aplicar o dano exato (40 ou 150)
                var bodies = new DynamicArray<ComponentBody>();
                subsystemBodies.FindBodiesAroundPoint(proj.Position.XZ, 1.5f, bodies);

                foreach (ComponentBody body in bodies)
                {
                    if (body.Entity == proj.Owner?.Entity) continue;

                    float dist = Vector3.Distance(body.Position + new Vector3(0, 0.9f, 0), proj.Position);
                    if (dist < 1.1f)
                    {
                        var health = body.Entity.FindComponent<ComponentHealth>();
                        if (health != null)
                        {
                            // No Survivalcraft, 1.0f de Health equivale a ~100-150 HP padrão;
                            // convertemos escala para que 150 mate na hora e 40 tire ~40% da vida base.
                            float danoNormalizado = dano / 100f;
                            health.Injure(danoNormalizado, proj.Owner, false, "Baleado");

                            // Se atingiu um colonizador, alerta todos os colonizadores próximos!
                            var faccao = body.Entity.FindComponent<ComponentFaccaoNPC>();
                            if (faccao != null && faccao.Tipo == TipoFaccao.Colonizador && proj.Owner != null)
                            {
                                ComponentFaccaoNPC.AlertarColonizadores(Project, body.Position, proj.Owner);
                            }

                            proj.ToRemove = true;
                            paraRemover.Add(proj);
                            break;
                        }
                    }
                }
            }

            foreach (var p in paraRemover)
                m_danosCustomizados.Remove(p);
        }
    }

    // =========================================================================
    // 4. ROUPAS (MILITAR, INDÍGENA E COLONIZADOR)
    // =========================================================================
    public class RoupaMilitarBlock : ClothingBlock
    {
        public const int Index = 304;
    }

    public class RoupaIndioBlock : ClothingBlock
    {
        public const int Index = 305;
    }

    public class RoupaColonizadorBlock : ClothingBlock
    {
        public const int Index = 306;
    }

    // =========================================================================
    // 5. IA DAS FACÇÕES (CAÇADORES, ÍNDIOS E COLONIZADORES)
    // =========================================================================
    public enum TipoFaccao
    {
        Cacador,
        Indio,
        Colonizador
    }

    public class ComponentFaccaoNPC : Component, IUpdateable
    {
        public TipoFaccao Tipo;
        private ComponentCreature m_creature;
        private ComponentChaseBehavior m_chase;
        private SubsystemPlayers m_players;
        private SubsystemBodies m_bodies;
        private SubsystemProjectiles m_projectiles;
        private float m_cooldownTiro;

        private static readonly HashSet<ComponentCreature> m_inimigosDosColonizadores = new HashSet<ComponentCreature>();

        public UpdateOrder UpdateOrder => UpdateOrder.Default;

        protected override void Load(ValuesDictionary valuesDictionary, IdToEntityMap idToEntityMap)
        {
            m_creature = Entity.FindComponent<ComponentCreature>(true);
            m_chase = Entity.FindComponent<ComponentChaseBehavior>();
            m_players = Project.FindSubsystem<SubsystemPlayers>(true);
            m_bodies = Project.FindSubsystem<SubsystemBodies>(true);
            m_projectiles = Project.FindSubsystem<SubsystemProjectiles>(true);

            string tipoStr = valuesDictionary.GetValue("TipoFaccao", "Cacador");
            Enum.TryParse(tipoStr, out Tipo);
        }

        public static void AlertarColonizadores(Project project, Vector3 pos, ComponentCreature atacante)
        {
            if (atacante != null)
                m_inimigosDosColonizadores.Add(atacante);
        }

        public void Update(float dt)
        {
            if (m_creature.ComponentHealth.Health <= 0f) return;
            m_cooldownTiro -= dt;

            ComponentCreature alvo = BuscarAlvo();
            if (alvo != null)
            {
                m_chase?.Attack(alvo, 30f, 60f, true);
                TentarAtirarNoAlvo(alvo);
            }
        }

        private ComponentCreature BuscarAlvo()
        {
            Vector3 minhaPos = m_creature.ComponentBody.Position;

            // 1. Regras contra o Jogador
            foreach (ComponentPlayer player in m_players.ComponentPlayers)
            {
                if (player.ComponentHealth.Health <= 0f) continue;
                float dist = Vector3.Distance(minhaPos, player.ComponentBody.Position);

                if (Tipo == TipoFaccao.Cacador && dist <= ModConfig.DistanciaAgressaoCacador)
                {
                    return player; // Caçador mete pipoco se chegar muito perto
                }

                if (Tipo == TipoFaccao.Colonizador)
                {
                    bool usandoRoupaIndio = EstaUsandoRoupaIndio(player);
                    bool naListaNegra = m_inimigosDosColonizadores.Contains(player);

                    // Se usar roupa de índio ou já tiver atirado neles, metralha o jogador!
                    if ((usandoRoupaIndio || naListaNegra) && dist <= ModConfig.DistanciaAgressaoColonizador)
                    {
                        return player;
                    }
                }
            }

            // 2. Regras entre NPCs e Animais
            var corposProximos = new DynamicArray<ComponentBody>();
            m_bodies.FindBodiesAroundPoint(minhaPos.XZ, 22f, corposProximos);

            foreach (ComponentBody body in corposProximos)
            {
                var outraCriatura = body.Entity.FindComponent<ComponentCreature>();
                if (outraCriatura == null || outraCriatura == m_creature || outraCriatura.ComponentHealth.Health <= 0f)
                    continue;

                var outraFaccao = body.Entity.FindComponent<ComponentFaccaoNPC>();

                // Índios atacam Caçadores
                if (Tipo == TipoFaccao.Indio && outraFaccao != null && outraFaccao.Tipo == TipoFaccao.Cacador)
                    return outraCriatura;

                // Caçadores caçam animais selvagens (que não são NPCs nem jogadores)
                if (Tipo == TipoFaccao.Cacador && outraFaccao == null && !(outraCriatura is ComponentPlayer))
                    return outraCriatura;
            }

            return null;
        }

        private bool EstaUsandoRoupaIndio(ComponentPlayer player)
        {
            var clothing = player.ComponentClothing;
            if (clothing == null) return false;

            foreach (ClothingSlot slot in Enum.GetValues(typeof(ClothingSlot)))
            {
                foreach (int itemValue in clothing.GetClothes(slot))
                {
                    if (Terrain.ExtractContents(itemValue) == RoupaIndioBlock.Index)
                        return true;
                }
            }
            return false;
        }

        private void TentarAtirarNoAlvo(ComponentCreature alvo)
        {
            if (m_cooldownTiro > 0f) return;

            Vector3 origem = m_creature.ComponentBody.Position + new Vector3(0, 1.4f, 0);
            Vector3 destino = alvo.ComponentBody.Position + new Vector3(0, 1.0f, 0);
            Vector3 dir = Vector3.Normalize(destino - origem);

            // Colonizadores e Caçadores usam armas de fogo; Índios usam flechas/lanças
            int projBlock = (Tipo == TipoFaccao.Indio)
                ? Terrain.MakeBlockValue(192) // Flecha
                : Terrain.MakeBlockValue(213); // Bala de mosquete

            float dano = (Tipo == TipoFaccao.Colonizador) ? 150f : 40f;
            m_cooldownTiro = (Tipo == TipoFaccao.Colonizador && m_inimigosDosColonizadores.Contains(alvo))
                ? 0.25f // Rajada se você atirou neles!
                : 1.2f;

            Projectile p = m_projectiles.FireProjectile(projBlock, origem + dir * 0.7f, dir * 70f, Vector3.Zero, m_creature);
            SubsystemArmasDanos.RegistrarDanoProjetil(p, dano);
        }
    }

    // =========================================================================
    // 6. MOTO PILOTÁVEL (MONTARIA MOTORIZADA)
    // =========================================================================
    public class ComponentMoto : Component, IUpdateable
    {
        private ComponentBody m_body;
        private ComponentMount m_mount;
        public UpdateOrder UpdateOrder => UpdateOrder.Default;

        protected override void Load(ValuesDictionary valuesDictionary, IdToEntityMap idToEntityMap)
        {
            m_body = Entity.FindComponent<ComponentBody>(true);
            m_mount = Entity.FindComponent<ComponentMount>(true);
        }

        public void Update(float dt)
        {
            ComponentRider rider = m_mount.Rider;
            if (rider == null) return;

            var player = rider.Entity.FindComponent<ComponentPlayer>();
            if (player == null) return;

            // Lê controles de movimento do jogador montado na moto
            Vector3 moveInput = player.ComponentInput.PlayerInput.Move;
            Vector3 forward = m_body.Matrix.Forward;
            forward.Y = 0f;
            if (forward.LengthSquared() > 0.001f)
                forward = Vector3.Normalize(forward);

            // Acelera para frente/trás e gira
            float aceleracao = moveInput.Z * ModConfig.VelocidadeMoto;
            m_body.Velocity = new Vector3(forward.X * aceleracao, m_body.Velocity.Y, forward.Z * aceleracao);

            if (MathF.Abs(moveInput.X) > 0.05f)
            {
                Quaternion rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -moveInput.X * 2.2f * dt);
                m_body.Rotation = Quaternion.Normalize(m_body.Rotation * rot);
            }
        }
    }

    // =========================================================================
    // 7. GERAÇÃO DE ESTRUTURAS NO MAPA (ACAMPAMENTOS)
    // =========================================================================
    public class SubsystemEstruturasMapa : SubsystemTerrain
    {
        private readonly Game.Random m_random = new Game.Random();

        public void GerarAcampamento(int x, int y, int z)
        {
            // Base de madeira / chão limpo 5x5
            for (int dx = -2; dx <= 2; dx++)
            {
                for (int dz = -2; dz <= 2; dz++)
                {
                    ChangeCell(x + dx, y - 1, z + dz, Terrain.MakeBlockValue(5)); // Tábuas
                    ChangeCell(x + dx, y, z + dz, 0); // Limpa mato
                }
            }

            // Fogueira no centro (bloco de fogo/fornalha) e Baú de suprimentos
            ChangeCell(x, y, z, Terrain.MakeBlockValue(104)); // Fogueira/Campfire
            ChangeCell(x + 2, y, z, Terrain.MakeBlockValue(45)); // Baú (Chest)

            // Tenda simples com lã/madeira
            for (int dz = -1; dz <= 1; dz++)
            {
                ChangeCell(x - 2, y, z + dz, Terrain.MakeBlockValue(72));
                ChangeCell(x - 2, y + 1, z + dz, Terrain.MakeBlockValue(72));
            }
        }
    }
}
