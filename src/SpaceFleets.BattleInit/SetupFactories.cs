using SpaceFleets.Contracts;

namespace SpaceFleets.BattleInit;

// Typed construction ports. Their concrete products belong to the bot and world stages.
public delegate TBot BotFactory<out TBot>(BotRef bot);
public delegate TWorld WorldFactory<out TWorld>(BattleCreated battle);
